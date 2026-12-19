using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using SimpleWamp.Core;

namespace SimpleWamp.App
{
    internal static class Ports
    {
        private const int AfInet = 2, AfInet6 = 23;
        private const int OwnerPidListener = 3;
        private const uint InsufficientBuffer = 122;

        internal static bool IsAvailable(int port)
        {
            // Check listeners explicitly, then use an ordinary (non-exclusive, non-reuse) bind.
            // An exclusive test can reject a clean restart while old connections finish closing.
            if (Owners(port, false).Count != 0 || Probe(port)) return false;
            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                try { socket.Bind(new IPEndPoint(IPAddress.Loopback, port)); return true; }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse ||
                    e.SocketErrorCode == SocketError.AccessDenied) { return false; }
            }
        }

        internal static int? ListeningOwner(int port, Predicate<int> matches = null)
        {
            return Owners(port, false).Concat(Owners(port, true)).Where(pid => matches == null || matches(pid))
                .Select(pid => (int?)pid).FirstOrDefault();
        }

        internal static PortConflictDetails IdentifyConflict(int port, int? pid) =>
            PortConflictDetails.Resolve(port, pid, ExecutableName);

        private static string ExecutableName(int pid)
        {
            using (var handle = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, pid))
            {
                if (!handle.IsInvalid)
                {
                    var path = new StringBuilder(32768);
                    int size = path.Capacity;
                    if (Native.QueryFullProcessImageName(handle, 0, path, ref size)) return Path.GetFileName(path.ToString());
                }
            }
            try
            {
                using (var process = Process.GetProcessById(pid)) return process.ProcessName;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is Win32Exception)
            {
                return null;
            }
        }

        internal static bool Probe(int port)
        {
            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                socket.Blocking = false;
                try { socket.Connect(IPAddress.Loopback, port); return true; }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock ||
                    e.SocketErrorCode == SocketError.InProgress)
                {
                    return socket.Poll(100_000, SelectMode.SelectWrite) &&
                        (int)socket.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Error) == 0;
                }
                catch (SocketException) { return false; }
            }
        }

        private static IReadOnlyList<int> Owners(int port, bool v6)
        {
            int family = v6 ? AfInet6 : AfInet;
            int bytes = 0;
            var status = GetExtendedTcpTable(IntPtr.Zero, ref bytes, false, family, OwnerPidListener, 0);
            for (int attempt = 0; attempt < 4 && status == InsufficientBuffer && bytes >= sizeof(uint); attempt++)
            {
                int capacity = bytes;
                var table = Marshal.AllocHGlobal(capacity);
                try
                {
                    status = GetExtendedTcpTable(table, ref bytes, false, family, OwnerPidListener, 0);
                    if (status != 0) continue;
                    // MIB_TCPROW_OWNER_PID and MIB_TCP6ROW_OWNER_PID are arrays of native DWORDs/bytes.
                    int count = Marshal.ReadInt32(table);
                    int rowSize = v6 ? 56 : 24;
                    if (count < 0 || count > (capacity - sizeof(uint)) / rowSize) break;
                    var found = new List<int>();
                    for (int i = 0; i < count; i++)
                    {
                        var row = IntPtr.Add(table, sizeof(uint) + i * rowSize);
                        int portOffset = v6 ? 20 : 8;
                        int localPort = Marshal.ReadByte(row, portOffset) * 256 + Marshal.ReadByte(row, portOffset + 1);
                        if (localPort != port) continue;
                        var address = new byte[v6 ? 16 : 4];
                        Marshal.Copy(IntPtr.Add(row, v6 ? 0 : 4), address, 0, address.Length);
                        var ip = new IPAddress(address);
                        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
                        if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Loopback))
                            found.Add(Marshal.ReadInt32(row, v6 ? 52 : 20));
                    }
                    return found;
                }
                finally { Marshal.FreeHGlobal(table); }
            }
            return Array.Empty<int>();
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern uint GetExtendedTcpTable(IntPtr table, ref int length, bool order, int family, int tableClass, uint reserved);
    }
}
