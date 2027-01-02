using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using Content.Client._RMC14.NightVision;
using Content.Client._RMC14.Xenonids;
using RMCXenoDamageVisualsSystem = Content.Client._RMC14.Xenonids.Damage.RMCXenoDamageVisualsSystem;
using Content.Client.CMU14.Sprite;
using Content.IntegrationTests.Fixtures;
using Content.Packaging;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Damage;
using Content.Shared.Body;
using Content.Shared.Humanoid;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Packaging.AssetProcessing;
using Robust.Packaging.AssetProcessing.Passes;
using Robust.Server.GameStates;
using Robust.Shared.ContentPack;
using Robust.Shared.Graphics;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Performance;

[TestFixture]
public sealed partial class CMUActorSpriteTest : GameTest
{
    private static readonly ProtoId<StartingGearPrototype> Rifleman = "CMGearRiflemanEquipped";
    // Bake mounts test-only limb and wound sheets that remain in the client's resource cache.
    public override PoolSettings PoolSettings => new() { Connected = true, Fresh = true, Destructive = true };

    [Test]
    public async Task RiflemanAndRunnerCrowdKeepsEquipmentAndRestoresChangingLayers()
    {
        var map = await Pair.CreateTestMap();
        NetEntity human = default;
        NetEntity runner = default;
        await Server.WaitAssertion(() =>
        {
            var marine = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var xeno = SEntMan.SpawnAtPosition("CMXenoRunner", map.GridCoords);
            Server.System<SharedStationSpawningSystem>().EquipStartingGear(marine,
                SProtoMan.Index(Rifleman));
            var pvs = Server.System<PvsOverrideSystem>();
            pvs.AddSessionOverride(marine, ServerSession!);
            pvs.AddSessionOverride(xeno, ServerSession!);
            human = SEntMan.GetNetEntity(marine);
            runner = SEntMan.GetNetEntity(xeno);
        });
        await Pair.RunTicksSync(10);
        var skin = await Bake("Textures/Mobs/Species/Human/parts.rsi/", "Skin");
        var hive = await Bake("Textures/CMU14/Mobs/Xenos/Runner/runner.rsi/", "Hive");
        await Client.WaitAssertion(() =>
        {
            var actors = Client.System<CMUActorSpriteSystem>();
            var wounds = Client.System<RMCXenoDamageVisualsSystem>();
            var sprites = Client.System<SpriteSystem>();
            var marine = CEntMan.GetEntity(human);
            var xeno = CEntMan.GetEntity(runner);
            var body = CComp<SpriteComponent>(marine);
            var creature = CComp<SpriteComponent>(xeno);
            var location = CComp<TransformComponent>(marine).Coordinates;
            var limbs = new[] { HumanoidVisualLayers.Chest, HumanoidVisualLayers.Head,
                HumanoidVisualLayers.LLeg, HumanoidVisualLayers.LFoot,
                HumanoidVisualLayers.RArm, HumanoidVisualLayers.LArm, HumanoidVisualLayers.RLeg,
                HumanoidVisualLayers.RFoot, HumanoidVisualLayers.LHand, HumanoidVisualLayers.RHand };
            foreach (var limb in limbs)
            {
                Assert.That(sprites.TryGetLayer((marine, body), limb, out var l, false), Is.True);
                Assert.That(l!.State.IsValid, Is.True, $"Missing {limb}");
                sprites.LayerSetRsi(l, skin, l.State);
            }
            // The jumpsuit key is a blank insertion point. Inspect its actual clothing art.
            var uniform = body.LayerData.FirstOrDefault(l => l.Visible &&
                l.State.Name?.Contains("INNERCLOTHING", StringComparison.OrdinalIgnoreCase) == true);
            Assert.That(uniform, Is.Not.Null);
            var suit = uniform!.State;
            sprites.SetBaseRsi((xeno, creature), hive);
            sprites.LayerSetRsiState((xeno, creature), XenoVisualLayers.Base, "alive");
            sprites.LayerSetRsiState((xeno, creature), RMCDamageVisualLayers.Base, "runner_walk_1");
            sprites.LayerSetVisible((xeno, creature), RMCDamageVisualLayers.Base, true);
            var pose = (SpriteComponent.Layer) creature[XenoVisualLayers.Base];
            var damage = (SpriteComponent.Layer) creature[RMCDamageVisualLayers.Base];
            static int Count(SpriteComponent sprite) => sprite.LayerData.Count(l => l.Visible && !l.Blank);
            var before = Count(body);
            var injured = Count(creature);
            var bounds = sprites.GetLocalBounds((marine, body));
            var xenoBounds = sprites.GetLocalBounds((xeno, creature));
            var people = new List<Entity<SpriteComponent>> { (marine, body) };
            var xenos = new List<Entity<SpriteComponent>> { (xeno, creature) };
            Entity<SpriteComponent> Copy(EntityUid source, SpriteComponent original)
            {
                var uid = CEntMan.SpawnAtPosition(null, location);
                var copy = CEntMan.EnsureComponent<SpriteComponent>(uid);
                sprites.CopySprite((source, original), (uid, copy));
                return (uid, copy);
            }
            for (var i = 1; i < 60; i++)
            {
                var person = Copy(marine, body);
                CEntMan.EnsureComponent<VisualBodyComponent>(person.Owner);
                people.Add(person);
                xenos.Add(Copy(xeno, creature));
            }
            using var handle = new SpriteCounter();
            void Refresh()
            {
                actors.FrameUpdate(0);
                foreach (var alien in xenos)
                    wounds.UpdateWound(alien);
            }

            int Draw()
            {
                handle.Quads = 0;
                foreach (var person in people)
                    sprites.RenderSprite(person, handle, Angle.Zero, Angle.Zero, Vector2.Zero);
                foreach (var alien in xenos)
                    sprites.RenderSprite(alien, handle, Angle.Zero, Angle.Zero, Vector2.Zero);
                return handle.Quads;
            }

            Assert.That(Draw(), Is.EqualTo((before + injured) * 60));
            foreach (var person in people)
                actors.QueueBody(person.Owner);
            Refresh();
            var after = people.Sum(p => Count(p.Comp)) + xenos.Sum(p => Count(p.Comp));
            Assert.That(Draw(), Is.EqualTo(after));
            TestContext.Out.WriteLine($"60 riflemen and 60 wounded runners, {(before + injured) * 60} -> {after} texture quads");
            Assert.That(Count(body), Is.EqualTo(before - 7));
            Assert.That(Count(creature), Is.EqualTo(injured - 1));
            Assert.That(after, Is.EqualTo((before + injured - 8) * 60));
            Assert.That(uniform.State, Is.EqualTo(suit));
            Assert.That(sprites.GetLocalBounds((marine, body)), Is.EqualTo(bounds));
            Assert.That(sprites.GetLocalBounds((xeno, creature)), Is.EqualTo(xenoBounds));
            Assert.That(damage.State.Name, Is.EqualTo("CMUinjured_alive_runner_walk_1"));

            // Only compare CPU work up to the drawing handle. No graphics driver or GPU
            // runs here. Keep timing informational so slower CI workers don't fail.
            void Restore()
            {
                foreach (var person in people)
                    actors.RestoreForCopy(person.Owner);
                foreach (var alien in xenos)
                    actors.RestoreForCopy(alien.Owner);
            }

            double Sample(bool refresh, bool draw)
            {
                const int frames = 60;
                var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < frames; i++)
                {
                    if (refresh)
                        Refresh();
                    if (draw)
                        Draw();
                }
                return Stopwatch.GetElapsedTime(start).TotalMicroseconds / frames;
            }

            var original = new double[7];
            var packed = new double[7];
            var checks = new double[7];
            Sample(true, true);
            for (var i = 0; i < original.Length; i++)
            {
                Restore();
                Assert.That(Draw(), Is.EqualTo((before + injured) * 60));
                original[i] = Sample(false, true);
                Refresh();
                checks[i] = Sample(true, false);
                packed[i] = Sample(true, true);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            Refresh();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            TestContext.Out.WriteLine($"Median CPU us per frame: original {original.Order().ElementAt(3):F1}, " +
                $"packed including checks {packed.Order().ElementAt(3):F1}, checks {checks.Order().ElementAt(3):F1}, {bytes} B");
            Assert.That(Draw(), Is.EqualTo(after));
            Restore();
            Refresh();
            var originalColor = body.Color;
            sprites.SetColor((marine, body), originalColor.WithAlpha(0.5f));
            actors.FrameUpdate(0);
            Assert.That(Count(body), Is.EqualTo(before - 4), "only disjoint limbs during a fade");
            Assert.That(body[HumanoidVisualLayers.Head].Visible && body[HumanoidVisualLayers.LLeg].Visible, Is.True);
            sprites.SetColor((marine, body), originalColor);
            actors.FrameUpdate(0);
            Assert.That(Count(body), Is.EqualTo(before - 7));
            var bruise = body.LayerData.First(l => l.State.Name == "RArm_Brute_10");
            void BodyChanged()
            {
                actors.QueueBody(marine);
                actors.FrameUpdate(0);
            }
            sprites.LayerSetVisible(bruise, true);
            BodyChanged();
            Assert.That(body[HumanoidVisualLayers.LArm].Visible, Is.True);
            Assert.That(bruise.Visible, Is.True);
            sprites.LayerSetVisible(bruise, false);
            BodyChanged();
            Assert.That(Count(body), Is.EqualTo(before - 7));
            var arm = (SpriteComponent.Layer) body[HumanoidVisualLayers.LArm];
            var color = arm.Color;
            sprites.LayerSetColor(arm, Color.Red);
            BodyChanged();
            Assert.That(arm.Visible, Is.True);
            Assert.That(Count(body), Is.EqualTo(before - 4));
            sprites.LayerSetColor(arm, color);
            BodyChanged();
            Assert.That(Count(body), Is.EqualTo(before - 7));
            actors.RestoreBody(marine);
            sprites.LayerSetRsiState(arm, RSI.StateId.Invalid);
            actors.FrameUpdate(0);
            Assert.That(arm.Blank, Is.True);
            Assert.That(body[HumanoidVisualLayers.RArm].RsiState.Name, Is.EqualTo("r_arm"));
            Assert.That(body[HumanoidVisualLayers.RLeg].Visible, Is.True);
            var tint = creature.Color;
            var view = new Box2(-5, -5, 5, 5);
            bool InView(float x) => NightVisionOverlay.CanReachViewport(sprites, (xeno, creature), view, new Vector2(x, 0));
            Assert.That(InView(0f), Is.True);
            Assert.That(InView(5.9f), Is.True, "64px runner still touches the viewport");
            Assert.That(InView(10f), Is.False);
            var offset = creature.Offset;
            sprites.SetOffset((xeno, creature), new Vector2(-5, 0));
            sprites.SetVisible((xeno, creature), false);
            Assert.That(InView(10f), Is.True, "night vision can explicitly redraw a sprite in a container");
            sprites.SetVisible((xeno, creature), true);
            sprites.SetOffset((xeno, creature), offset);
            Assert.That(sprites.LayerMapTryGet((xeno, creature), RMCDamageVisualLayers.Base, out var slot, false), Is.True);
            sprites.AddBlankLayer((xeno, creature), slot);
            wounds.UpdateWound((xeno, creature));
            Assert.That(pose.Visible, Is.True);
            Assert.That(damage.State.Name, Is.EqualTo("runner_walk_1"));
            sprites.RemoveLayer((xeno, creature), slot);
            wounds.UpdateWound((xeno, creature));
            Assert.That(pose.Visible, Is.False);
            sprites.LayerSetVisible(damage, false);
            wounds.UpdateWound((xeno, creature));
            Assert.That(pose.Visible && !damage.Visible, Is.True);
            sprites.LayerSetVisible(damage, true);
            wounds.UpdateWound((xeno, creature));
            sprites.SetColor((xeno, creature), tint.WithAlpha(0.5f));
            wounds.UpdateWound((xeno, creature));
            Assert.That(pose.Visible, Is.True);
            Assert.That(damage.State.Name, Is.EqualTo("runner_walk_1"));
            sprites.SetColor((xeno, creature), tint);
            wounds.UpdateWound((xeno, creature));
            sprites.LayerSetRsiState(pose, "sleeping");
            wounds.UpdateWound((xeno, creature));
            Assert.That(pose.Visible && damage.Visible, Is.True);
            Assert.That(pose.State.Name, Is.EqualTo("sleeping"));
            Assert.That(damage.State.Name, Is.EqualTo("runner_walk_1"));
            sprites.LayerSetRsiState(damage, "runner_rest_1");
            wounds.UpdateWound((xeno, creature));
            Assert.That(damage.State.Name, Is.EqualTo("CMUinjured_sleeping_runner_rest_1"));
            Assert.That(pose.Visible, Is.False);
            sprites.LayerSetRsiState(pose, "crit");
            wounds.UpdateWound((xeno, creature));
            Assert.That(pose.Visible, Is.True, "stale resting damage cannot replace a critical pose");
            sprites.LayerSetRsiState(damage, "runner_downed_1");
            wounds.UpdateWound((xeno, creature));
            Assert.That(damage.State.Name, Is.EqualTo("CMUinjured_crit_runner_downed_1"));
            sprites.LayerSetRsiState(pose, "sleeping");
            wounds.UpdateWound((xeno, creature));
            var visuals = Client.System<XenoVisualizerSystem>();
            for (var i = 0; i < 9; i++)
                visuals.Update(0);
            Assert.That(pose.State.Name, Is.EqualTo("sleeping"));
            visuals.FrameUpdate(0);
            Assert.That(pose.State.Name, Is.EqualTo("alive"));
            Restore();
        });
    }

    // Run the actual engine sprite path, stopping exactly at the texture submission.
    private sealed class SpriteCounter() : DrawingHandleWorld(Texture.White)
    {
        public int Quads;
        public override void SetTransform(in Matrix3x2 matrix) { }
        public override void UseShader(ShaderInstance? shader) { }
        public override void DrawTextureRectRegion(Texture texture, Box2 quad, Color? modulate, UIBox2? subRegion) => Quads++;
        public override void DrawTextureRectRegion(Texture texture, in Box2Rotated quad, Color? modulate, UIBox2? subRegion) => Quads++;
        public override Matrix3x2 GetTransform() => throw new NotSupportedException();
        public override ShaderInstance? GetShader() => throw new NotSupportedException();
        public override void DrawRect(Box2 rect, Color color, bool filled) => throw new NotSupportedException();
        public override void DrawRect(in Box2Rotated rect, Color color, bool filled) => throw new NotSupportedException();
        public override void DrawRects(ReadOnlySpan<WorldRect> rects) => throw new NotSupportedException();
        public override void DrawRectsUnmodulated(ReadOnlySpan<WorldRect> rects) => throw new NotSupportedException();
        public override void DrawTextureRects(Texture texture, ReadOnlySpan<WorldTextureRect> rects) => throw new NotSupportedException();
        public override void DrawTextureRectsUnmodulated(Texture texture, ReadOnlySpan<WorldTextureRect> rects) => throw new NotSupportedException();
        public override void DrawCircle(Vector2 position, float radius, Color color, bool filled) => throw new NotSupportedException();
        public override void DrawLine(Vector2 from, Vector2 to, Color color) => throw new NotSupportedException();
        public override void DrawTexture(Texture texture, Vector2 position, Color? modulate) => throw new NotSupportedException();
        public override void RenderInRenderTarget(IRenderTarget target, Action a, Color? clearColor) => throw new NotSupportedException();
        public override void DrawPrimitives(DrawPrimitiveTopology topology, Texture texture,
            ReadOnlySpan<DrawVertexUV2DColor> vertices) => throw new NotSupportedException();
        public override void DrawPrimitives(DrawPrimitiveTopology topology, Texture texture, ReadOnlySpan<ushort> indices,
            ReadOnlySpan<DrawVertexUV2DColor> vertices) => throw new NotSupportedException();
        public override void RenderSpritePostShaders(Entity<SpriteComponent> sprite,
            IReadOnlyList<SpriteComponent.PostShaderEntry> shaders, Angle eye, Angle world, Vector2 position, Direction? direction)
            => throw new NotSupportedException();
    }

    private async Task<RSI> Bake(string source, string name)
    {
        var files = new Dictionary<string, byte[]>();
        await Client.WaitAssertion(() =>
        {
            var resources = Client.ResolveDependency<IResourceCache>();
            byte[] Read(string path)
            {
                using var stream = resources.ContentFileRead("/" + source + path);
                using var bytes = new MemoryStream();
                stream.CopyTo(bytes);
                return bytes.ToArray();
            }
            files["meta.json"] = Read("meta.json");
            using var meta = JsonDocument.Parse(files["meta.json"]);
            foreach (var state in meta.RootElement.GetProperty("states").EnumerateArray())
            {
                var file = state.GetProperty("name").GetString() + ".png";
                files[file] = Read(file);
            }
        });
        using var output = new MemoryStream();
        using var zip = new ZipArchive(output, ZipArchiveMode.Update);
        var bake = new CMUActorSpritePass();
        var sink = new AssetPassZipWriter(zip);
        sink.AddDependency(bake);
        AssetGraph.CalculateGraph([bake, sink]);
        foreach (var (file, data) in files)
            bake.InjectFileFromMemory(source + file, data);
        bake.InjectFinished();
        await sink.FinishedTask;
        foreach (var entry in zip.Entries)
        {
            using var input = entry.Open();
            using var bytes = new MemoryStream();
            input.CopyTo(bytes);
            files[entry.Name] = bytes.ToArray();
        }
        RSI result = default!;
        await Client.WaitAssertion(() =>
        {
            var resources = Client.ResolveDependency<IResourceCache>();
            var root = new MemoryContentRoot();
            var copy = $"Textures/CMU14/TestCrowd{name}.rsi";
            foreach (var (file, data) in files)
                root.AddOrUpdateFile(new ResPath(copy + "/" + file), data);
            resources.AddRoot(ResPath.Root, root);
            result = resources.GetResource<RSIResource>("/" + copy).RSI;
        });
        return result;
    }
}
