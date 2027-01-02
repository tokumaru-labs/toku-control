using System;
using System.IO;

namespace TokuControl;

// Local, single-direction IPC. No request body, device access or hardware
// identifiers are passed between the UI and the optional reader.
internal static class CpuTemperatureProtocol
{
    internal const string Service = "GCM90CpuReader";
    internal const string ClientKey = @"SYSTEM\CurrentControlSet\Services\" + Service + @"\Parameters";
    // Only this local preview used the broken idle-timeout listener. Do not
    // replace an unknown, modified or newer installation.
    internal const string IdleBugImage = Service + ".exe=pXARFlDIAL4rwAWhzUfzdyjK9O6Aj5pzFJ2syLQpekM=";
    internal const string Pipe = "GCM90.CpuTemperature.v1";
    internal const int Bytes = 8;
    internal const int IdleMilliseconds = 15000;
    const int Magic = 0x31545043;
    internal static bool Valid(int milliC) => milliC >= 1000 && milliC <= 130000;
    internal static byte[] Pack(int milliC)
    {
        var frame = new byte[Bytes];
        BitConverter.GetBytes(Magic).CopyTo(frame, 0);
        BitConverter.GetBytes(Valid(milliC) ? milliC : 0).CopyTo(frame, 4);
        return frame;
    }
    internal static int Unpack(byte[] frame)
    {
        if (frame.Length != Bytes || BitConverter.ToInt32(frame, 0) != Magic) throw new InvalidDataException();
        int n = BitConverter.ToInt32(frame, 4);
        if (n != 0 && !Valid(n)) throw new InvalidDataException();
        return n;
    }
}
