using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Superluminal.Audio;

public sealed record LinuxAudioOutput(string SinkName, string MonitorName, string Description, uint Index)
{
    public override string ToString() => Description;
}

// A sink-input is a playback stream, not an output device or a microphone.
public sealed record LinuxAudioStream(uint Index, uint SinkIndex, uint? ClientIndex,
    string? Serial, string? ProcessId, string ApplicationName, string? MediaName)
{
    public override string ToString() => string.IsNullOrWhiteSpace(MediaName) || MediaName == ApplicationName
        ? $"{ApplicationName} (stream {Index})" : $"{ApplicationName} — {MediaName} (stream {Index})";

    // Titles can change while a track plays; do not use them as stream identity.
    public bool SameStream(LinuxAudioStream other) =>
        Index == other.Index && ClientIndex == other.ClientIndex &&
        Serial == other.Serial && ProcessId == other.ProcessId;
}

[SupportedOSPlatform("linux")]
public static class LinuxAudioOutputs
{
    // Deliberately list playback sinks and their monitor sources, never microphones.
    public static async Task<LinuxAudioOutput[]> ListAsync()
    {
        string json = await RunPactlAsync("--format=json", "list", "sinks").ConfigureAwait(false);
        return ParseSinks(json);
    }

    internal static LinuxAudioOutput[] ParseSinks(string json)
    {
        using var document = JsonDocument.Parse(json);
        var outputs = new List<LinuxAudioOutput>();
        foreach (var sink in document.RootElement.EnumerateArray())
        {
            string? name = StringProperty(sink, "name");
            string? monitor = StringProperty(sink, "monitor_source");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(monitor))
                continue;
            string description = StringProperty(sink, "description") ?? name;
            outputs.Add(new LinuxAudioOutput(name, monitor, description, IndexProperty(sink, "index") ?? uint.MaxValue));
        }
        return outputs.OrderBy(o => o.Description, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static async Task<LinuxAudioStream[]> ListStreamsAsync()
    {
        string json = await RunPactlAsync("--format=json", "list", "sink-inputs").ConfigureAwait(false);
        return ParseStreams(json);
    }

    internal static LinuxAudioStream[] ParseStreams(string json)
    {
        using var document = JsonDocument.Parse(json);
        var streams = new List<LinuxAudioStream>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            uint? index = IndexProperty(item, "index");
            uint? sink = IndexProperty(item, "sink");
            if (index == null || index == uint.MaxValue || sink == null || sink == uint.MaxValue) continue;
            var props = item.TryGetProperty("properties", out var value) && value.ValueKind == JsonValueKind.Object
                ? value : default;
            string app = StringProperty(props, "application.name")
                ?? StringProperty(props, "application.process.binary")
                ?? StringProperty(props, "node.name")
                ?? "Playback stream";
            streams.Add(new LinuxAudioStream(index.Value, sink.Value, IndexProperty(item, "client"),
                StringProperty(props, "object.serial"), StringProperty(props, "application.process.id"),
                app, StringProperty(props, "media.name")));
        }
        return streams.OrderBy(s => s.ApplicationName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Index).ToArray();
    }

    public static async Task<(LinuxAudioOutput Output, LinuxAudioStream Stream)> ResolveStreamAsync(LinuxAudioStream selected)
    {
        // Revalidate before opening the monitor, rather than using a stale index.
        var streams = await ListStreamsAsync().ConfigureAwait(false);
        var stream = streams.FirstOrDefault(selected.SameStream)
            ?? throw new InvalidOperationException("The selected application stream is no longer available. Start playback, refresh applications and Apply again.");
        var outputs = await ListAsync().ConfigureAwait(false);
        var sink = outputs.FirstOrDefault(o => o.Index == stream.SinkIndex)
            ?? throw new InvalidOperationException("The selected stream's playback output is no longer available. Refresh applications and Apply again.");
        return (sink, stream);
    }

    public static async Task<LinuxAudioOutput> ResolveAsync(LinuxAudioOutput? selectedOutput)
    {
        string sink = selectedOutput?.SinkName ??
            (await RunPactlAsync("get-default-sink").ConfigureAwait(false)).Trim();
        var outputs = await ListAsync().ConfigureAwait(false);
        return outputs.FirstOrDefault(o => o.SinkName == sink)
            ?? throw new InvalidOperationException("The requested playback output is unavailable. Refresh outputs and Apply again.");
    }

    private static string? StringProperty(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static uint? IndexProperty(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out var property))
            return null;
        if (property.ValueKind == JsonValueKind.Number && property.TryGetUInt32(out uint number))
            return number;
        if (property.ValueKind == JsonValueKind.String && uint.TryParse(property.GetString(), out uint parsed))
            return parsed;
        return null;
    }

    private static async Task<string> RunPactlAsync(params string[] arguments)
    {
        var info = new ProcessStartInfo("pactl")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = info };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("Could not start pactl.");
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException("Install pulseaudio-utils (pactl and parec) and try again.", ex);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException("Could not connect to the desktop audio server: " +
                    (await error.ConfigureAwait(false)).Trim());
            return await output.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync().ConfigureAwait(false);
            throw new InvalidOperationException("The desktop audio server did not respond. Check pactl info.");
        }
    }
}
