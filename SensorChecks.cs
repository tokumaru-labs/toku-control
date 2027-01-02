using System.IO;

namespace TokuControl;

internal static class SensorChecks
{
    internal static void Check(Dictionary<string, object> checks)
    {
        var power = CpuPackagePower.Packages([("RAPL_Package0_PKG", 81367.79), ("RAPL_Package0_Core0_CORE", 5000),
            ("_Total", 120000), ("RAPL_Package1_PKG", double.NaN), ("RAPL_Package2_PKG", -1)]);
        checks["only CPU package mW becomes average W"] = power.Count == 1 && power[0].Value == "81.4 W";
        var none = GpuSensorSource.Format("GPU", default, default);
        checks["missing native temperatures and RPM remain absent"] = none.Count == 0;
        var windows = GpuSensorSource.Format("GPU", new(537, 780, 3000), default);
        checks["WDDM units and no estimated watts"] = windows.Count == 2 && windows[0].Value == "53.7 °C" && windows[1].Value == "780 RPM";
        int[] log = new int[513]; log[0] = log.Length * sizeof(int);
        void Set(int index, int value) { log[2 * index + 1] = 1; log[2 * index + 2] = value; }
        Set(8, 54); Set(14, 0); Set(27, 62); Set(23, 10); Set(73, 42);
        var amd = GpuSensorSource.Format("AMD", new(537, 0, 0), GpuSensorSource.Decode(log));
        checks["driver readings merged per GPU with stopped fan and board watts"] =
            amd.Select(x => x.Value).SequenceEqual(["54 °C", "62 °C", "0 RPM", "42 W"]);
        Set(8, 9999); Set(14, -1); Set(27, 0); Set(23, -1); log[147] = 0;
        checks["unsupported, corrupt and sentinel metrics rejected"] = GpuSensorSource.Decode(log) == default && GpuSensorSource.Decode([]) == default;
        var local = SensorClient.Combine(windows, power, new([], "offline"));
        checks["native readings survive missing optional provider"] = local.Values.Count == 3;
        var tempFrame = CpuTemperatureProtocol.Pack(55450);
        int measured = CpuTemperatureClient.ReadFrameAsync(new MemoryStream(tempFrame), default).GetAwaiter().GetResult();
        var withCpu = CpuTemperatureClient.WithReading(local, measured);
        checks["temperature frame with CPU and GPU in the same view"] = measured == 55450 &&
            withCpu.Values.Count == local.Values.Count + 1 && withCpu.Values[0].CpuTemperature &&
            withCpu.Values[0].Value.EndsWith(" °C", StringComparison.Ordinal);
        var failed = CpuTemperatureClient.WithReading(local, 0);
        checks["no zero temperature when hardware unavailable"] = !failed.Values.Any(v => v.CpuTemperature)
            && failed.CpuNote != null && failed.Values.Count == local.Values.Count;
        static bool Reject(byte[] frame)
        {
            try { CpuTemperatureClient.ReadFrameAsync(new MemoryStream(frame), default).GetAwaiter().GetResult(); return false; }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException) { return true; }
        }
        var corrupt = tempFrame.ToArray();
        BitConverter.GetBytes(int.MaxValue).CopyTo(corrupt, 4);
        checks["invalid magic, clipped and invalid temperatures rejected"] = Reject(corrupt) && Reject(tempFrame[..7]) && Reject(new byte[8]);
        var present = SensorClient.Parse("""{"Text":"Core (Tctl/Tdie)","SensorId":"/amdcpu/0/temperature/2","Value":"55.4 °C"}"""u8.ToArray());
        var missing = SensorClient.Parse("""{"Text":"CPU Package","SensorId":"/intelcpu/0/temperature/0","Value":"0 °C"}"""u8.ToArray());
        checks["existing local package sensor preferred over service"] = present.Values is [{ CpuTemperature: true }] &&
            missing.Values.Count == 0 && SensorClient.Combine(windows, power, present).Values.Any(v => v.CpuTemperature);
        using (var setup = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "GCM90CpuSetup.exe")))
        using (var different = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "GCM90GlobeReader.exe")))
            checks["CPU and Globe installers are not interchangeable"] = CpuTemperatureClient.MatchesBuild(setup)
                && !CpuTemperatureClient.MatchesBuild(different) && !CpuTemperatureClient.MatchesBuild(new MemoryStream([1,2,3]));
        var both = SensorClient.Combine(windows, power, new([new("CPU", "65 °C", "TEMP")], "ok"));
        checks["optional readings have separate source labels"] = both.Values.Count == 4 && both.Values.Last().Name == "LHM / CPU";
    }

    internal static void CheckLive(MonitorSampler sampler, Dictionary<string, object> checks)
    {
        SensorResult Read() => sampler.ReadAsync(new(false, false, false, true), CancellationToken.None)
            .GetAwaiter().GetResult().Sensors!;
        var first = Read();
        checks["sensors share cached sample between polls"] = ReferenceEquals(first, Read());
        Thread.Sleep(6150);
        var second = Read();
        checks["sensor sample refreshed"] = !ReferenceEquals(first, second);
        checks["live sensor output"] = second.Values.Where(v => !v.Name.StartsWith("LHM / ", StringComparison.Ordinal)).ToArray();
        checks["sensor result after refresh"] = second.Status;
        sampler.ReadAsync(default, CancellationToken.None).GetAwaiter().GetResult();
        var resumed = Read();
        checks["sensor resume discards stale sample and package delta"] = !ReferenceEquals(second, resumed)
            && !resumed.Values.Any(v => v.Name.StartsWith("CPU #", StringComparison.Ordinal));
    }
}
