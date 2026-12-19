using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace PeteKonnect.Core.Find;

/// <summary>What the AI may do besides answering.</summary>
public enum AiWeb { None, Search, SearchAndRead }

public interface IAi
{
    /// <summary>Asks for an answer in the shape of a JSON schema.</summary>
    Task<JsonElement> AskAsync(string system, string prompt, string schema, AiWeb web, CancellationToken ct);
}

/// <summary>Runs the Claude Code that is installed on this computer, with the account it is signed in to.</summary>
public sealed class ClaudeAi(string model) : IAi
{
    public static string? FindExe()
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));
        foreach (var folder in folders)
        {
            try { var exe = Path.Combine(folder, "claude.exe"); if (Path.IsPathFullyQualified(exe) && File.Exists(exe)) return exe; }
            catch (ArgumentException) { }
        }
        return null;
    }

    public async Task<JsonElement> AskAsync(string system, string prompt, string schema, AiWeb web, CancellationToken ct)
    {
        var exe = FindExe() ?? throw new FindException("Claude Code wasn't found on this computer, so the AI steps can't run.");
        // An empty folder and no settings: the answer doesn't depend on the user's own projects, memory or tools.
        var folder = Directory.CreateTempSubdirectory("petekonnect-ai-").FullName;
        try
        {
            var info = new ProcessStartInfo(exe)
            {
                WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            string tools = web switch { AiWeb.Search => "WebSearch", AiWeb.SearchAndRead => "WebSearch,WebFetch", _ => "" };
            foreach (var a in new[] { "-p", "--output-format", "json", "--no-session-persistence", "--strict-mcp-config", "--setting-sources", "", "--tools", tools,
                "--system-prompt", system, "--json-schema", schema }) info.ArgumentList.Add(a);
            if (web != AiWeb.None) { info.ArgumentList.Add("--allowedTools"); info.ArgumentList.Add(tools); }
            if (model.Length > 0) { info.ArgumentList.Add("--model"); info.ArgumentList.Add(model); }

            using var process = Process.Start(info) ?? throw new FindException("Claude Code couldn't be started.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(web == AiWeb.None ? 5 : 15));
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.ReadToEndAsync(timeout.Token);
                try { await process.StandardInput.WriteAsync(prompt.AsMemory(), timeout.Token); process.StandardInput.Close(); }
                catch (IOException) { } // it stopped early: its output says why
                await process.WaitForExitAsync(timeout.Token);
                return ReadAnswer(await output, await error);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(CancellationToken.None); } catch (InvalidOperationException) { }
                ct.ThrowIfCancellationRequested();
                throw new FindException("The AI took too long and was stopped.");
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public static JsonElement ReadAnswer(string output, string error)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.At("structured_output") is { ValueKind: JsonValueKind.Object } answer && root.At("is_error")?.ValueKind != JsonValueKind.True) return answer.Clone();
            var text = root.Str("result");
            throw new FindException("The AI didn't give a usable answer" + (text.Length > 0 ? ": " + Short(text) : "."));
        }
        catch (JsonException)
        {
            var text = error.Trim().Length > 0 ? error : output;
            throw new FindException("The AI step failed" + (text.Trim().Length > 0 ? ": " + Short(text) : "."));
        }
    }

    static string Short(string text) { text = text.Trim().ReplaceLineEndings(" "); return text.Length > 300 ? text[..300] + "…" : text; }
}
