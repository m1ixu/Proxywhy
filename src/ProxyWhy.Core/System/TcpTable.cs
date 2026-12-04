using System.Net;
using System.Runtime.InteropServices;

namespace ProxyWhy.Core;

internal static class TcpTable
{
    internal readonly record struct Row(IPAddress Address, int Port, int Pid);

    public static IEnumerable<Row> Listeners()
    {
        foreach (var row in Read(ipv4: true))
            yield return row;
        foreach (var row in Read(ipv4: false))
            yield return row;
    }

    private static IEnumerable<Row> Read(bool ipv4)
    {
        const int ownerPidListener = 3;
        var version = ipv4 ? 2 : 23;
        var size = 0;
        _ = GetExtendedTcpTable(IntPtr.Zero, ref size, true, version, ownerPidListener, 0);
        if (size <= 0)
            yield break;

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var result = GetExtendedTcpTable(buffer, ref size, true, version, ownerPidListener, 0);
            if (result != 0)
                yield break;

            var count = Marshal.ReadInt32(buffer);
            var stride = ipv4 ? 24 : 56;
            for (var i = 0; i < count; i++)
            {
                var row = buffer + 4 + (i * stride);
                if (ipv4)
                {
                    var address = unchecked((uint)Marshal.ReadInt32(row, 4));
                    var port = HostPort(Marshal.ReadInt32(row, 8));
                    var pid = Marshal.ReadInt32(row, 20);
                    yield return new Row(new IPAddress(address), port, pid);
                }
                else
                {
                    var bytes = new byte[16];
                    Marshal.Copy(row, bytes, 0, 16);
                    var port = HostPort(Marshal.ReadInt32(row, 20));
                    var pid = Marshal.ReadInt32(row, 52);
                    yield return new Row(new IPAddress(bytes), port, pid);
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static int HostPort(int raw)
    {
        var value = raw & 0xFFFF;
        return ((value & 0xFF) << 8) | ((value >> 8) & 0xFF);
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int ipVersion, int tableClass, uint reserved);
}
