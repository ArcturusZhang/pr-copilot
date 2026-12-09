// Licensed under the MIT License.

using System.Text;

namespace PrCopilot.Viewer;

internal static class MonitorDebugLogReader
{
    public static (string[] NewLines, long NewOffset, bool Truncated) ReadIncremental(string debugFile, long fromOffset)
    {
        try
        {
            if (!File.Exists(debugFile))
                return (Array.Empty<string>(), 0, false);

            using var stream = new FileStream(debugFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var fileLength = stream.Length;

            var truncated = fileLength < fromOffset;
            var readFrom = truncated ? 0L : fromOffset;

            if (fileLength <= readFrom)
                return (Array.Empty<string>(), fileLength, truncated);

            const int MaxReadBytes = 1024 * 1024;
            stream.Seek(readFrom, SeekOrigin.Begin);
            var bytesToRead = (int)Math.Min(fileLength - readFrom, MaxReadBytes);
            var buffer = new byte[bytesToRead];
            var bytesRead = stream.Read(buffer, 0, buffer.Length);

            var bomOffset = 0;
            if (readFrom == 0 && bytesRead >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
                bomOffset = 3;
            var text = Encoding.UTF8.GetString(buffer, bomOffset, bytesRead - bomOffset);

            var newOffset = readFrom + bytesRead;
            if (text.Length > 0 && !text.EndsWith('\n'))
            {
                var lastNewline = text.LastIndexOf('\n');
                if (lastNewline < 0)
                {
                    var holdOffset = bytesRead >= MaxReadBytes ? readFrom + bytesRead : readFrom;
                    return (Array.Empty<string>(), holdOffset, truncated);
                }
                var completeText = text[..(lastNewline + 1)];
                newOffset = readFrom + bomOffset + Encoding.UTF8.GetByteCount(completeText);
                text = completeText;
            }

            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var filtered = new List<string>();
            foreach (var rawLine in lines)
            {
                var line = rawLine.TrimEnd('\r').Trim();
                if (string.IsNullOrEmpty(line))
                    continue;
                if (line.Contains("[Heartbeat]", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (line.Contains("Version check", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (line.StartsWith("DEBUG|", StringComparison.OrdinalIgnoreCase))
                    line = line[6..];
                filtered.Add(line);
            }
            return (filtered.ToArray(), newOffset, truncated);
        }
        catch
        {
            return (Array.Empty<string>(), fromOffset, false);
        }
    }
}
