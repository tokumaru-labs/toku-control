using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ServiceProcess;
using BlackSharp.Driver.Configuration;
using BlackSharp.Driver.Devices;
using BlackSharp.Hardware.Abstractions.Enums;
using BlackSharp.Hardware.CPU;
using BlackSharp.Hardware.CPU.Provider;

namespace TokuControl.CpuReader;

// Only the protected reader service creates this object. Neither constructing it
// nor running the sensor-selection fixtures loads a driver.
internal sealed class CpuProbe : IDisposable
{
    private readonly object gate = new object();
    private bool attempted, disposed;
    private DriverDevice driver;
    private IReadOnlyList<CPUHardware> processors;

    internal int ReadMilliCelsius()
    {
        lock (gate)
        {
            if (disposed) return 0;
            try
            {
                if (!attempted)
                {
                    attempted = true;
                    Open();
                }
                if (processors == null) return 0;
                int hottest = 0;
                foreach (var cpu in processors)
                {
                    cpu.Refresh();
                    if (!cpu.LastRefreshSucceeded) continue;
                    foreach (var sensor in cpu.Sensors)
                    {
                        if (sensor.SensorType != SensorType.Temperature) continue;
                        hottest = Math.Max(hottest, SampleMilliCelsius(cpu.ID, sensor.ID, sensor.Unit, sensor.Value));
                    }
                }
                return hottest;
            }
            catch (Exception)
            {
                // Driver startup and sampling can throw even when using TryOpen.
                // Never return a previous value or restart a failing driver in a loop.
                CloseDriver();
                return 0;
            }
        }
    }

    // Match the provider's stable, package-scoped IDs. Localized display names,
    // distances to TjMax, per-core values and CCD temperatures are not substitutes.
    internal static int SampleMilliCelsius(string cpuId, string sensorId, string unit, double? value)
    {
        if (string.IsNullOrEmpty(cpuId) || !cpuId.StartsWith("CPU/", StringComparison.Ordinal) ||
            cpuId.Length == 4 || unit != "°C" || !(value is double c && c >= 1 && c <= 130)) return 0;
        for (int i = 4; i < cpuId.Length; i++)
            if (cpuId[i] < '0' || cpuId[i] > '9') return 0;
        if (sensorId != cpuId + "/Temperature/Package" && sensorId != cpuId + "/Temperature/TctlTdie") return 0;
        return (int)Math.Round(c * 1000, MidpointRounding.AwayFromZero);
    }

    private static bool DriverServiceAbsent()
    {
        // BlackSharp normally supports sharing and replacing an existing HAWK
        // service. Decline even a stopped registration belonging to another app.
        try
        {
            using var service = new ServiceController { ServiceName = "HAWK" };
            _ = service.Status;
            return false;
        }
        catch (InvalidOperationException e) when (e.InnerException is Win32Exception error && error.NativeErrorCode == 1060)
        {
            return true; // ERROR_SERVICE_DOES_NOT_EXIST
        }
    }

    private void Open()
    {
        var options = new DriverOptions
        {
            DriverExtractionDirectory = AppDomain.CurrentDomain.BaseDirectory
        };
        // BlackSharp.Driver 1.0.1 checks the extracted image against both its
        // embedded resource and this vendor-supplied SHA3-512 pin before loading.
        if (string.IsNullOrEmpty(options.ExpectedDriverHash) || !DriverServiceAbsent()) return;
        if (!DriverDevice.TryOpen(out driver, out _, options)) return;
        var provider = new CPUHardwareProvider(driver, new CPUHardwareProviderOptions
        {
            IncludeTemperatureSensors = true,
            MaximumAmdCCDSensors = 0,
            IncludeLoadSensors = false,
            IncludeDetailedLoadSensors = false,
            IncludeClockSensors = false,
            IncludeRatioSensors = false,
            IncludeVoltageSensors = false,
            IncludePowerSensors = false,
            IncludeEnergySensors = false,
            IncludeResidencySensors = false,
            IncludeStatusSensors = false,
            IncludeAmdPmtSensors = false,
            IncludeIntelLastLevelCacheMisses = false
        });
        processors = provider.DiscoverCPUHardware();
        if (processors.Count == 0) CloseDriver();
    }

    private void CloseDriver()
    {
        processors = null;
        var device = driver;
        driver = null;
        device?.Dispose();
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            CloseDriver();
        }
    }
}
