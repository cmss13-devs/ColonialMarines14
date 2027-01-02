using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Content.Client.IconSmoothing;
using Content.IntegrationTests.Fixtures;
using Content.Packaging;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.Utility;
using Robust.Packaging.AssetProcessing;
using Robust.Packaging.AssetProcessing.Passes;
using Robust.Shared.ContentPack;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using static Robust.Client.GameObjects.SpriteComponent;

namespace Content.IntegrationTests.CMU14.Performance;

[TestFixture]
public sealed class CMUWallSpriteTest : GameTest
{
    // The temporary wall sheet stays mounted and cached for the lifetime of this client.
    public override PoolSettings PoolSettings => new() { Connected = true, Fresh = true, Destructive = true };

    [Test]
    public async Task PackedWallMatchesEveryDirectionAndRestoresIndividualLayers()
    {
        const string source = "Textures/_RMC14/Structures/Walls/hybrisa_rock.rsi/";
        const string copy = "Textures/CMU14/TestPackedWall.rsi";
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
        var bake = new CMUWallSpritePass();
        var sink = new AssetPassZipWriter(zip);
        sink.AddDependency(bake);
        AssetGraph.CalculateGraph([bake, sink]);
        foreach (var (name, bytes) in files)
            bake.InjectFileFromMemory(source + name, bytes);
        bake.InjectFinished();
        await sink.FinishedTask;
        foreach (var entry in zip.Entries)
        {
            using var input = entry.Open();
            using var bytes = new MemoryStream();
            input.CopyTo(bytes);
            files[entry.Name] = bytes.ToArray();
        }

        await Client.WaitAssertion(() =>
        {
            var resources = Client.ResolveDependency<IResourceCache>();
            var root = new MemoryContentRoot();
            foreach (var (name, bytes) in files)
                root.AddOrUpdateFile(new ResPath(copy + "/" + name), bytes);
            resources.AddRoot(ResPath.Root, root);
            var rsi = resources.GetResource<RSIResource>("/" + copy).RSI;
            CheckPixels(rsi, files, "rock");
            CheckPixels(rsi, files, "rock_border");

            var maps = Client.System<SharedMapSystem>();
            var map = maps.CreateMap(out var id, runMapInit: true);
            var grid = maps.CreateGridEntity(id);
            var tile = new Tile(Client.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                maps.SetTile(grid, new Vector2i(x, y), tile);

            EntityUid Wall(float x, float y) => CEntMan.SpawnAtPosition("RMCWallHybrisaRock",
                new EntityCoordinates(grid.Owner, new Vector2(x + 0.5f, y + 0.5f)));
            var uid = Wall(0, 0);
            var smooth = CComp<IconSmoothComponent>(uid);
            var system = Client.System<IconSmoothSystem>();
            var sprite = CComp<SpriteComponent>(uid);
            var layers = sprite.LayerData.ToArray();
            system.FrameUpdate(0);
            var visible = layers.Count(l => l.Visible);
            Assert.That(visible, Is.GreaterThanOrEqualTo(4));
            Client.System<SpriteSystem>().SetBaseRsi((uid, sprite), rsi);
            void Refresh()
            {
                system.DirtyNeighbours(uid, smooth);
                system.FrameUpdate(0);
            }
            Refresh();
            Assert.That(layers.Count(l => l.Visible), Is.EqualTo(visible - 3));
            Assert.That(layers.Any(l => l.Visible && l.State.Name == "CMUwall_rock_0000"), Is.True);
            var diagonal = Wall(1, 1);
            Refresh();
            Assert.That(layers.Count(l => l.Visible), Is.EqualTo(visible));
            Assert.That(layers.Any(l => l.Visible && l.State.Name == "rock2"), Is.True);
            CEntMan.DeleteEntity(diagonal);
            Refresh();
            Assert.That(layers.Count(l => l.Visible), Is.EqualTo(visible - 3));

            for (var i = 0; i < 100; i++)
            {
                var state = i % 2 == 0 ? "rock" : "rock_border";
                system.SetStateBase(uid, smooth, state);
                system.SetStateBase(uid, smooth, state);
                system.FrameUpdate(0);
                Assert.That(layers.Any(l => l.State.Name == $"CMUwall_{state}_0000"), Is.True);
            }
            Assert.That(sprite.LayerData, Is.EqualTo(layers));
            sprite.GranularLayersRendering = true;
            Refresh();
            Assert.That(layers.Count(l => l.Visible), Is.EqualTo(visible));
            Assert.That(layers.Count(l => l.State.Name == "rock_border0"), Is.EqualTo(4));
            CEntMan.DeleteEntity(map);
        });
    }

    private static void CheckPixels(RSI rsi, Dictionary<string, byte[]> files, string prefix)
    {
        DirectionOffset[] offsets =
            [DirectionOffset.None, DirectionOffset.CounterClockwise, DirectionOffset.Flip, DirectionOffset.Clockwise];
        var states = IconSmoothSystem.CMUIndexWalls(rsi, prefix);
        Assert.That(states.Count, Is.EqualTo(32));
        var originals = Enumerable.Range(0, 8).Select(i => Image.Load<Rgba32>(files[prefix + i + ".png"])).ToArray();
        try
        {
            foreach (var (key, state) in states)
            {
                using var packed = Image.Load<Rgba32>(files[state.Id.Name + ".png"]);
                var pattern = key.ToString("D4");
                for (var d = 0; d < 4; d++)
                for (var y = 0; y < 32; y++)
                for (var x = 0; x < 32; x++)
                {
                    Rgba32 expected = default;
                    for (var c = 0; c < 4; c++)
                    {
                        var frame = (int) ((RsiDirection) d).OffsetRsiDir(offsets[c]);
                        var pixel = originals[pattern[c] - '0'][x + frame % 2 * 32, y + frame / 2 * 32];
                        if (pixel.A == 0)
                            continue;
                        if (expected.A != 0)
                            Assert.Fail("Overlapping source pixels must never be combined");
                        expected = pixel;
                    }
                    var actual = (int) ((RsiDirection) d).OffsetRsiDir(state.Offset);
                    if (packed[x + actual % 2 * 32, y + actual / 2 * 32] != expected)
                        Assert.Fail($"{prefix} {pattern} direction {d} differs at {x},{y}");
                }
            }
        }
        finally
        {
            foreach (var image in originals)
                image.Dispose();
        }
    }
}
