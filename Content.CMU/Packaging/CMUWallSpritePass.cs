using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Robust.Packaging.AssetProcessing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Packaging;

/// <summary>Add optional states to the package. Keep the original states, license and attribution.</summary>
public sealed class CMUWallSpritePass : AssetPass
{
    private const string Root = "Textures/_RMC14/Structures/Walls/";
    private readonly ConcurrentDictionary<string, AssetFile> _files = new(StringComparer.Ordinal);

    protected override AssetFileAcceptResult AcceptFile(AssetFile file)
    {
        var path = file.Path;
        if (!path.StartsWith(Root, StringComparison.Ordinal))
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

    private void Pack(AssetFile meta)
    {
        using var stream = meta.Open();
        var json = JsonNode.Parse(stream)!;
        if (json["size"]?["x"]?.GetValue<int>() != 32 || json["size"]?["y"]?.GetValue<int>() != 32 ||
            json["states"] is not JsonArray states || json["load"] != null)
        {
            SendFile(meta);
            return;
        }

        var folder = meta.Path[..^"meta.json".Length];
        var names = states.Where(s => s!["directions"]?.GetValue<int>() == 4 && s["delays"] == null)
            .Select(s => s!["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var count = states.Count;
        foreach (var name in names.Where(n => n.EndsWith('0')).Order(StringComparer.Ordinal))
        {
            var prefix = name[..^1];
            if (Enumerable.Range(0, 8).All(i => names.Contains(prefix + i)))
                PackFamily(folder, prefix, states);
        }

        if (states.Count == count)
            SendFile(meta);
        else
            SendFileFromMemory(meta.Path, JsonSerializer.SerializeToUtf8Bytes(json));
    }

    private void PackFamily(string folder, string prefix, JsonArray states)
    {
        var sources = new List<Image<Rgba32>>(8);
        try
        {
            for (var i = 0; i < 8; i++)
            {
                if (!_files.TryGetValue($"{folder}{prefix}{i}.png", out var file))
                    return;
                using var input = file.Open();
                var image = Image.Load<Rgba32>(input);
                sources.Add(image);
                if (image.Width != 64 || image.Height != 64)
                    return;
            }

            using var output = new Image<Rgba32>(64, 64);
            foreach (var pattern in CMUWallSheet.Patterns)
            {
                var name = $"CMUwall_{prefix}_{pattern}";
                var path = $"{folder}{name}.png";
                if (_files.ContainsKey(path) || !CMUWallSheet.Compose(sources, pattern, output))
                    continue;

                using var png = new MemoryStream();
                output.SaveAsPng(png);
                SendFileFromMemory(path, png.ToArray());
                states.Add(new JsonObject { ["name"] = name, ["directions"] = 4 });
            }
        }
        finally
        {
            foreach (var source in sources)
                source.Dispose();
        }
    }
}
