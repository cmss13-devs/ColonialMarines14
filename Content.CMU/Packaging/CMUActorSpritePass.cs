using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Robust.Packaging.AssetProcessing;

namespace Content.Packaging;

/// <summary>
/// Produce optional composites from static layers of the same RSI.
/// All original states and attribution still pass through the normal packer.
/// </summary>
public sealed class CMUActorSpritePass : AssetPass
{
    private const string Human = "Textures/Mobs/Species/Human/parts.rsi/";
    private const string Xenos = "Textures/CMU14/Mobs/Xenos/";
    private readonly ConcurrentDictionary<string, AssetFile> _files = new(StringComparer.Ordinal);

    protected override AssetFileAcceptResult AcceptFile(AssetFile file)
    {
        var path = file.Path;
        if (!path.StartsWith(Human, StringComparison.Ordinal) && !path.StartsWith(Xenos, StringComparison.Ordinal))
            return AssetFileAcceptResult.Pass;

        if (path.EndsWith(".rsi/meta.json", StringComparison.Ordinal))
        {
            _files[path] = file;
            return AssetFileAcceptResult.Consumed;
        }

        if (path.EndsWith(".png", StringComparison.Ordinal))
            _files[path] = file;
        return AssetFileAcceptResult.Pass;
    }

    protected override void AcceptFinished()
    {
        foreach (var (path, file) in _files)
        {
            if (path.EndsWith("/meta.json", StringComparison.Ordinal))
                RunJob(() => Pack(file));
        }
    }

    private void Pack(AssetFile file)
    {
        using var input = file.Open();
        var meta = JsonNode.Parse(input)!;
        if (meta["states"] is not JsonArray states || meta["load"] != null)
        {
            SendFile(file);
            return;
        }

        var frameWidth = meta["size"]!["x"]!.GetValue<int>();
        var frameHeight = meta["size"]!["y"]!.GetValue<int>();
        var folder = file.Path[..^"meta.json".Length];
        var originals = states.Count;
        var directions = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var state in states)
        {
            var count = state!["directions"]?.GetValue<int>() ?? 1;
            if (count is 1 or 4 && state["delays"] == null)
                directions[state["name"]!.GetValue<string>()] = count;
        }
        if (folder == Human)
        {
            // Preserve the disjoint alternatives for translucent sprites and partial bodies.
            Add("CMUlimbs_arms", true, "r_arm", "l_arm", "r_leg");
            Add("CMUlimbs_hands", true, "r_foot", "l_hand", "r_hand");
            Add("CMUbody_m", false, "torso_m", "head_m");
            Add("CMUbody_f", false, "torso_f", "head_f");
            Add("CMUbody_limbs", false, "r_arm", "l_arm", "r_leg", "l_leg");
            Add("CMUbody_ends", false, "l_foot", "r_foot", "l_hand", "r_hand");
        }
        else
        {
            foreach (var name in directions.Keys.Order(StringComparer.Ordinal))
            {
                if (name.Length < 3 || name[^2] != '_' || name[^1] is < '1' or > '3')
                    continue;
                var kind = name[..^2];
                if (kind.EndsWith("_walk", StringComparison.Ordinal))
                    Add("CMUinjured_alive_" + name, false, "alive", name);
                else if (kind.EndsWith("_rest", StringComparison.Ordinal))
                    Add("CMUinjured_sleeping_" + name, false, "sleeping", name);
                else if (kind.EndsWith("_downed", StringComparison.Ordinal))
                {
                    Add("CMUinjured_crit_" + name, false, "crit", name);
                    Add("CMUinjured_dead_" + name, false, "dead", name);
                }
                else if (kind.EndsWith("_fortify", StringComparison.Ordinal))
                    Add("CMUinjured_fortify_" + name, false, "fortify", name);
            }
        }

        if (states.Count == originals)
            SendFile(file);
        else
            SendFileFromMemory(file.Path, JsonSerializer.SerializeToUtf8Bytes(meta));

        void Add(string name, bool disjoint, params string[] parts)
        {
            if (!directions.TryGetValue(parts[0], out var count) || _files.ContainsKey(folder + name + ".png"))
                return;

            var width = frameWidth * (count == 4 ? 2 : 1);
            var height = frameHeight * (count == 4 ? 2 : 1);
            using var result = new Image<Rgba32>(width, height);
            foreach (var part in parts)
            {
                if (directions.GetValueOrDefault(part) != count || !_files.TryGetValue(folder + part + ".png", out var source))
                    return;
                using var stream = source.Open();
                using var image = Image.Load<Rgba32>(stream);
                if (image.Width != width || image.Height != height)
                    return;
                for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var pixel = image[x, y];
                    if (pixel.A == 0)
                        continue;
                    // An overlapping layer must completely replace the pixel underneath.
                    // The client additionally requires full opacity when using these states.
                    if (result[x, y].A != 0 && (disjoint || pixel.A != 255))
                        return;
                    result[x, y] = pixel;
                }
            }
            using var png = new MemoryStream();
            result.SaveAsPng(png);
            SendFileFromMemory(folder + name + ".png", png.ToArray());
            states.Add(new JsonObject { ["name"] = name, ["directions"] = count });
        }
    }
}
