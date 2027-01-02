using System.ComponentModel;
using System.Globalization;
using System.IO;
using State = TokuControl.LocalReaderTransport.Installation;
using Endpoint = TokuControl.LocalReaderTransport.Endpoint;

namespace TokuControl;

internal static class CpuTemperatureClient
{
    internal static State Inspect() => LocalReaderTransport.Inspect(Endpoint.Cpu);
    internal static bool NeedsIdleFix()
    {
        if (Inspect() != State.Ready) return false;
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(CpuTemperatureProtocol.ClientKey);
            return key?.GetValue("InstalledFiles") is string[] files &&
                files.Contains(CpuTemperatureProtocol.IdleBugImage, StringComparer.Ordinal);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        { return false; }
    }
    internal static Task<int> SetupAsync(bool remove, bool update = false) => LocalReaderTransport.SetupAsync(Endpoint.Cpu, remove, update);
    internal static bool MatchesBuild(Stream binary) => LocalReaderTransport.MatchesBuild(Endpoint.Cpu, binary);

    internal static async Task<int> ReadFrameAsync(Stream stream, CancellationToken token)
    {
        var frame = new byte[CpuTemperatureProtocol.Bytes];
        await stream.ReadExactlyAsync(frame, token);
        return CpuTemperatureProtocol.Unpack(frame);
    }

    internal static async Task<SensorResult> AddAsync(SensorResult native, CancellationToken token)
    {
        if (Inspect() != State.Ready || native.Values.Any(x => x.CpuTemperature)) return native;
        try
        {
            int temp = await LocalReaderTransport.ReadAsync(Endpoint.Cpu, ReadFrameAsync, token);
            return WithReading(native, temp);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidDataException or UnauthorizedAccessException
            or TimeoutException or OperationCanceledException or InvalidOperationException or System.Security.SecurityException)
        {
            return native with { CpuNote = UiLang.T("CPU温度を取得できません", "CPU reader unavailable") };
        }
    }

    internal static SensorResult WithReading(SensorResult native, int temp)
    {
        if (!CpuTemperatureProtocol.Valid(temp))
            return native with { CpuNote = UiLang.T("CPU温度なし・取得元を確認", "No CPU temp · See Sources") };
        var reading = new SensorReading(UiLang.T("CPU / 温度", "CPU / Temp"),
            (temp / 1000d).ToString("0.0", CultureInfo.InvariantCulture) + " °C", "TEMP", true);
        return new([reading, .. native.Values], native.Values.Count > 0 ? native.Status : UiLang.T("PCから取得", "LOCAL PC"));
    }
}
