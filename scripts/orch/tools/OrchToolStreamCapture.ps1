# OrchToolStreamCapture.ps1 - bounded, draining capture for the adapter's CLI streams.
# Windows PowerShell 5.1. Uses only the .NET standard library; no packages.
# Each stream is drained to EOF, but at most Limit bytes are retained. The caller
# rejects Overflow with a generic code; no raw output is returned or audited.

$script:OrchToolMaxStreamBytes = 2 * 1024 * 1024

if (-not ([System.Management.Automation.PSTypeName]'OrchTools.BoundedStream').Type) {
    Add-Type -Language CSharp -TypeDefinition @'
using System;
using System.IO;
using System.Threading.Tasks;

namespace OrchTools
{
    public sealed class BoundedStreamResult
    {
        public byte[] Bytes;
        public bool Overflow;
        public long TotalBytes;
    }

    public static class BoundedStream
    {
        public static Task<BoundedStreamResult> ReadAsync(Stream stream, int limit)
        {
            if (stream == null) throw new ArgumentNullException("stream");
            if (limit < 0) throw new ArgumentOutOfRangeException("limit");
            return Task.Run(() => Read(stream, limit));
        }

        private static BoundedStreamResult Read(Stream stream, int limit)
        {
            var retained = new MemoryStream();
            var buffer = new byte[8192];
            long total = 0;
            bool overflow = false;
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (overflow) continue;
                int room = limit - (int)retained.Length;
                if (read <= room)
                {
                    retained.Write(buffer, 0, read);
                }
                else
                {
                    if (room > 0) retained.Write(buffer, 0, room);
                    overflow = true;
                }
            }
            return new BoundedStreamResult
            {
                Bytes = retained.ToArray(),
                Overflow = overflow,
                TotalBytes = total
            };
        }
    }
}
'@
}

function Start-OrchToolBoundedStreamRead {
    param([System.IO.Stream] $Stream, [int] $Limit)
    return [OrchTools.BoundedStream]::ReadAsync($Stream, $Limit)
}
