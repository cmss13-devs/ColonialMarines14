using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Robust.Packaging.AssetProcessing;

namespace Content.Packaging;

/// <summary>
/// Produce optional four-direction states from static layers of the same RSI.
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

        var width = meta["size"]!["x"]!.GetValue<int>() * 2;
        var height = meta["size"]!["y"]!.GetValue<int>() * 2;
        var folder = file.Path[..^"meta.json".Length];
        var originals = states.Count;
        var names = states.Where(s => s!["directions"]?.GetValue<int>() == 4 && s["delays"] == null)
            .Select(s => s!["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        if (folder == Human)
        {
            // The legs overlap one another, as do the feet. Keep one of each separate.
            Add("CMUlimbs_arms", true, "r_arm", "l_arm", "r_leg");
            Add("CMUlimbs_hands", true, "r_foot", "l_hand", "r_hand");
        }
        else if (names.Contains("alive"))
        {
            foreach (var name in names.Order(StringComparer.Ordinal))
            {
                if (name.EndsWith("_walk_1", StringComparison.Ordinal) ||
                    name.EndsWith("_walk_2", StringComparison.Ordinal) ||
                    name.EndsWith("_walk_3", StringComparison.Ordinal))
                    Add("CMUinjured_" + name, false, "alive", name);
            }
        }

        if (states.Count == originals)
            SendFile(file);
        else
            SendFileFromMemory(file.Path, JsonSerializer.SerializeToUtf8Bytes(meta));

        void Add(string name, bool disjoint, params string[] parts)
        {
            if (_files.ContainsKey(folder + name + ".png"))
                return;

            using var result = new Image<Rgba32>(width, height);
            foreach (var part in parts)
            {
                if (!names.Contains(part) || !_files.TryGetValue(folder + part + ".png", out var source))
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
                    // An overlapping wound must completely replace the pixel underneath.
                    // The client additionally requires full opacity when using these states.
                    if (result[x, y].A != 0 && (disjoint || pixel.A != 255))
                        return;
                    result[x, y] = pixel;
                }
            }
            using var png = new MemoryStream();
            result.SaveAsPng(png);
            SendFileFromMemory(folder + name + ".png", png.ToArray());
            states.Add(new JsonObject { ["name"] = name, ["directions"] = 4 });
        }
    }
}
