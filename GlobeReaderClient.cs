using System.IO;
using Endpoint = TokuControl.LocalReaderTransport.Endpoint;

namespace TokuControl;

internal static class GlobeReaderClient
{
    internal static LocalReaderTransport.Installation Inspect() => LocalReaderTransport.Inspect(Endpoint.Globe);
    internal static bool MatchesBuild(Stream binary) => LocalReaderTransport.MatchesBuild(Endpoint.Globe, binary);
    internal static Task<int> SetupAsync(bool remove) => LocalReaderTransport.SetupAsync(Endpoint.Globe, remove);
    internal static Task<GlobeAudit.Result> ReadAsync(CancellationToken cancellation) =>
        LocalReaderTransport.ReadAsync(Endpoint.Globe, ReadFrameAsync, cancellation);

    internal static async Task<GlobeAudit.Result> ReadFrameAsync(Stream input, CancellationToken token)
    {
        byte[] header = new byte[4];
        await input.ReadExactlyAsync(header, token);
        int length = BitConverter.ToInt32(header);
        if (length is < 9 or > GlobeAudit.MaxPayload) throw new InvalidDataException();
        var bytes = new byte[length];
        await input.ReadExactlyAsync(bytes, token);
        return GlobeAudit.Unpack(bytes);
    }

}
