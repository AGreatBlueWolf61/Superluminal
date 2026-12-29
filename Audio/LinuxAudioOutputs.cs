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

public sealed record LinuxAudioOutput(string SinkName, string MonitorName, string Description)
{
    public override string ToString() => Description;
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
            outputs.Add(new LinuxAudioOutput(name, monitor, description));
        }
        return outputs.OrderBy(o => o.Description, StringComparer.OrdinalIgnoreCase).ToArray();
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
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;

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
