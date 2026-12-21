using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace FinestSteelCalculator.App.Wpf.Services;

/// <summary>Sorteerija S2: üks avatud joonis dialoogi „Joonise detailid” eelvaate ja kontuuri valiku ajaks. Lapsprotsess
/// <c>Calculaator.exe --sorter-host --session &lt;vanem&gt;</c> hoiab Core'i <c>Drawing</c>-it mälus (hõljutus vajab kiiret vastust, joonise
/// uuesti lugemine võtaks sekundeid); <paramref name="executable"/> = null (testid) – sama mootor selles protsessis. Päringud käivad
/// järjest (üks korraga). Aja- või mälupiiri ületamisel ja tühistamisel tapetakse protsess; siis on sessioon lõppenud ja iga järgmine päring
/// vastab veaga. Valikud ei sõltu sessioonist: eksport kordab need (<see cref="SorterRequest.Choices"/>).</summary>
public sealed class SorterSession : IDisposable
{
    private readonly SorterSessionEngine? _local;
    private readonly Process? _process;
    private readonly StreamWriter? _input;
    private readonly long _memoryLimitBytes;
    private readonly TimeSpan _timeout;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _disposed;
    private string? _ended;

    private SorterSession(SorterSessionEngine? local, Process? process, long memoryLimitBytes, TimeSpan timeout)
    {
        _local = local;
        _process = process;
        _input = process?.StandardInput;
        _memoryLimitBytes = memoryLimitBytes;
        _timeout = timeout;
        if (process != null) _ = process.StandardError.ReadToEndAsync();
    }

    /// <summary>Käivitab sessiooni (lapsprotsessi) ja avab joonise; varasemad valikud korratakse. Vastuse <see cref="SorterSessionResponse.Analysis"/>
    /// on sama mis <c>analyze</c>. Kui protsess ei käivitu, on sessioon lõppenud ja vastus ütleb põhjuse.</summary>
    public static SorterSession Start(string? executable, long memoryLimitBytes, TimeSpan timeout)
    {
        if (executable == null) return new SorterSession(new SorterSessionEngine(), null, memoryLimitBytes, timeout);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory,
            StandardInputEncoding = new System.Text.UTF8Encoding(false), StandardOutputEncoding = new System.Text.UTF8Encoding(false)
        };
        foreach (var argument in new[] { SorterHostChild.Switch, SorterHostChild.SessionSwitch, Environment.ProcessId.ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(argument);
        try
        {
            var process = Process.Start(start) ?? throw new InvalidOperationException("Sorteerija protsess ei käivitunud.");
            return new SorterSession(null, process, memoryLimitBytes, timeout);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new SorterSession(null, null, memoryLimitBytes, timeout) { _ended = SorterTexts.Fmt(SorterTexts.HostStartFailed, ex.Message) };
        }
    }

    /// <summary>Kas sessioon on veel kasutatav (protsess elab).</summary>
    public bool IsAlive => !_disposed && _ended == null && (_local != null || _process is { HasExited: false });

    public async Task<SorterSessionResponse> SendAsync(SorterSessionRequest request, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_disposed) return new SorterSessionResponse { Error = SorterTexts.T(SorterTexts.SessionEnded) };
            if (_local != null) return await Task.Run(() => _local.Handle(request), ct).ConfigureAwait(false);
            if (_ended != null) return new SorterSessionResponse { Error = _ended };
            if (_process == null || _input == null || _process.HasExited) return End(SorterTexts.T(SorterTexts.SessionEnded));
            await _input.WriteLineAsync(JsonSerializer.Serialize(request, SorterHostChild.JsonOptions)).ConfigureAwait(false);
            await _input.FlushAsync().ConfigureAwait(false);
            var read = ReadAnswerAsync(_process.StandardOutput);
            var clock = Stopwatch.StartNew();
            while (!read.IsCompleted)
            {
                if (ct.IsCancellationRequested) { End(SorterTexts.T(SorterTexts.SessionEnded)); ct.ThrowIfCancellationRequested(); }
                try
                {
                    _process.Refresh();
                    if (!_process.HasExited && _process.PrivateMemorySize64 > _memoryLimitBytes)
                        return End(SorterTexts.Fmt(SorterTexts.HostMemory, _memoryLimitBytes / 1_048_576));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                if (clock.Elapsed > _timeout) return End(SorterTexts.Fmt(SorterTexts.HostTimeout, (int)_timeout.TotalSeconds));
                await Task.WhenAny(read, Task.Delay(50, CancellationToken.None)).ConfigureAwait(false);
            }
            var answer = await read.ConfigureAwait(false);
            if (answer != null) return answer;
            int code = _process.WaitForExit(2000) ? _process.ExitCode : -1;
            return End(SorterTexts.Fmt(SorterTexts.HostCrashed, code.ToString("X", CultureInfo.InvariantCulture)));
        }
        finally { _gate.Release(); }
    }

    private static async Task<SorterSessionResponse?> ReadAnswerAsync(StreamReader output)
    {
        while (await output.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (!line.StartsWith(SorterHostChild.SessionPrefix, StringComparison.Ordinal)) continue;
            try { return JsonSerializer.Deserialize<SorterSessionResponse>(line[SorterHostChild.SessionPrefix.Length..], SorterHostChild.JsonOptions); }
            catch (JsonException) { return null; }
        }
        return null;
    }

    private SorterSessionResponse End(string reason)
    {
        _ended = reason;
        Kill();
        return new SorterSessionResponse { Error = reason };
    }

    private void Kill()
    {
        try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); } catch (Exception) { }
    }

    /// <summary>Saadab <c>quit</c> ja ootab lühidalt; protsess, mis ei lõpeta, tapetakse.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_process == null) return;
        try
        {
            if (!_process.HasExited && _ended == null && _gate.Wait(0))
            {
                try { _input?.WriteLine(JsonSerializer.Serialize(new SorterSessionRequest { Op = SorterSessionRequest.QuitOp }, SorterHostChild.JsonOptions)); _input?.Flush(); }
                finally { _gate.Release(); }
            }
            if (!_process.WaitForExit(1000)) Kill();
        }
        catch (Exception) { Kill(); }
        finally { _process.Dispose(); }
    }
}
