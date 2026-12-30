using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace CodeReviewer.Hosting;

/// <summary>Reads the Windows table of listening TCP sockets, which names the owning process. .NET does not expose it.</summary>
internal static class TcpListenerTable
{
    private const int AddressFamilyIPv4 = 2;
    private const int AddressFamilyIPv6 = 23;
    private const int ListenersWithProcess = 3;
    private const uint Success = 0;
    private const uint InsufficientBuffer = 122;
    private const int HeaderSize = 4;
    private const int MaxAttempts = 5;

    /// <summary>Returns nothing when Windows does not provide the table.</summary>
    public static IReadOnlyList<int> FindProcessIds(int port)
    {
        // Sizes and offsets of MIB_TCPROW_OWNER_PID and MIB_TCP6ROW_OWNER_PID.
        IEnumerable<int> version4 = Find(AddressFamilyIPv4, port, rowSize: 24, portOffset: 8, processOffset: 20);
        IEnumerable<int> version6 = Find(AddressFamilyIPv6, port, rowSize: 56, portOffset: 20, processOffset: 52);
        return version4.Concat(version6).Distinct().ToList();
    }

    private static List<int> Find(int addressFamily, int port, int rowSize, int portOffset, int processOffset)
    {
        List<int> processIds = [];
        byte[] table = Read(addressFamily);
        if (table.Length < HeaderSize)
        {
            return processIds;
        }

        int count = BinaryPrimitives.ReadInt32LittleEndian(table);
        for (int index = 0; index < count && HeaderSize + ((index + 1) * rowSize) <= table.Length; index++)
        {
            ReadOnlySpan<byte> row = table.AsSpan(HeaderSize + (index * rowSize), rowSize);

            // The port is stored in network byte order.
            if (BinaryPrimitives.ReadUInt16BigEndian(row[portOffset..]) == port)
            {
                processIds.Add(BinaryPrimitives.ReadInt32LittleEndian(row[processOffset..]));
            }
        }

        return processIds;
    }

    private static byte[] Read(int addressFamily)
    {
        byte[] table = [];
        int size = 0;

        // The table can grow between the call that returns the size and the call that fills the buffer.
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            uint result = GetExtendedTcpTable(
                table.Length == 0 ? null : table,
                ref size,
                sort: false,
                addressFamily,
                ListenersWithProcess,
                reserved: 0);
            if (result == Success)
            {
                return table;
            }

            if (result != InsufficientBuffer)
            {
                break;
            }

            table = new byte[size];
        }

        return [];
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetExtendedTcpTable(
        byte[]? table,
        ref int size,
        [MarshalAs(UnmanagedType.Bool)] bool sort,
        int addressFamily,
        int tableClass,
        uint reserved);
}
