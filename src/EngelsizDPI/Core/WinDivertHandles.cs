using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace EngelsizDPI.Core;

/// <summary>GoodbyeDPI'ın paket filtresinin durumu.</summary>
internal enum FilterState
{
    Open,
    /// <summary>Sorgu çalıştı ama GoodbyeDPI'ın ana filtresi açık değil.</summary>
    Missing,
    /// <summary>Sorgu yapılamadı; filtre hakkında bir şey bilinmiyor.</summary>
    Unknown,
}

/// <summary>Açık bir WinDivert handle'ı: hangi süreç, hangi katman, hangi bayraklar.</summary>
internal readonly record struct WinDivertHandleInfo(uint ProcessId, uint Layer, ulong Flags);

/// <summary>
/// Bilgisayardaki açık WinDivert handle'larını listeler (WinDivert'in kendi "windivertctl list" aracının yöntemi:
/// REFLECT katmanı). Hiçbir paket yakalamaz.
///
/// Neden: filtresini açamayan GoodbyeDPI 20 saniye bekleyip öyle kapanır ve hatasını da ancak o zaman yazar.
/// Sürecin ayakta olması bu yüzden çalıştığı anlamına gelmez; sürücüye filtresinin açık olup olmadığı sorulur.
/// </summary>
internal static class WinDivertHandles
{
    public const uint LayerNetwork = 0, LayerReflect = 4;
    public const ulong FlagSniff = 0x1, FlagRecvOnly = 0x4, FlagNoInstall = 0x10;

    // WINDIVERT_ADDRESS (windivert.h, 2.2): 80 bayt; REFLECT verisi 16. bayttan başlar.
    private const int AddressSize = 80, EventOffset = 9, ProcessIdOffset = 24, LayerOffset = 28, FlagsOffset = 32;
    private const byte EventReflectOpen = 8;
    private const int ShutdownBoth = 3, ErrorNoData = 232, MaxPacket = 40 + 0xFFFF;

    /// <summary>GoodbyeDPI'ın (<paramref name="enginePid"/>) ana filtresi şu an açık mı?</summary>
    public static FilterState GetState(IntPtr lib, uint enginePid)
    {
        var (handles, error) = List(lib);
        if (handles is not null) return Evaluate(handles, (uint)Environment.ProcessId, enginePid);
        Log.Write($"WinDivert handle listesi alınamadı: hata {error}");
        return FilterState.Unknown;
    }

    /// <summary>
    /// Karar mantığı. Uygulamanın kendi tuttuğu handle (bkz. <see cref="WinDivertKeepAlive"/>) listede yoksa listeye
    /// güvenilmez. -9 yöntemi önce QUIC'i engelleyen ayrı bir filtre açar (DROP bayrağı); o açılıp ana filtre
    /// açılamayabileceği için yalnızca bayraksız ağ filtresi sayılır.
    /// </summary>
    internal static FilterState Evaluate(IReadOnlyList<WinDivertHandleInfo> handles, uint ownPid, uint enginePid)
    {
        if (!handles.Any(h => h.ProcessId == ownPid)) return FilterState.Unknown;
        return handles.Any(h => h.ProcessId == enginePid && h is { Layer: LayerNetwork, Flags: 0 })
            ? FilterState.Open
            : FilterState.Missing;
    }

    /// <summary>REFLECT katmanından gelen WINDIVERT_ADDRESS'i okur; "handle açık" olayı değilse null.</summary>
    internal static WinDivertHandleInfo? Parse(ReadOnlySpan<byte> address) =>
        address.Length < AddressSize || address[EventOffset] != EventReflectOpen
            ? null
            : new(BinaryPrimitives.ReadUInt32LittleEndian(address[ProcessIdOffset..]),
                  BinaryPrimitives.ReadUInt32LittleEndian(address[LayerOffset..]),
                  BinaryPrimitives.ReadUInt64LittleEndian(address[FlagsOffset..]));

    private static unsafe (List<WinDivertHandleInfo>? Handles, int Error) List(IntPtr lib)
    {
        var open = (delegate* unmanaged<byte*, uint, short, ulong, IntPtr>)NativeLibrary.GetExport(lib, "WinDivertOpen");
        var shutdown = (delegate* unmanaged<IntPtr, int, int>)NativeLibrary.GetExport(lib, "WinDivertShutdown");
        var recv = (delegate* unmanaged<IntPtr, byte*, uint, uint*, byte*, int>)NativeLibrary.GetExport(lib, "WinDivertRecv");
        var close = (delegate* unmanaged<IntPtr, int>)NativeLibrary.GetExport(lib, "WinDivertClose");

        IntPtr handle;
        fixed (byte* filter = "true\0"u8)
            handle = open(filter, LayerReflect, 0, FlagSniff | FlagRecvOnly | FlagNoInstall);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return (null, Marshal.GetLastSystemError());

        try
        {
            // Kapatılmış kuyruk, o an açık handle'lar okunduktan sonra ERROR_NO_DATA döner; kapatılmasaydı recv
            // yeni bir handle açılana kadar beklerdi.
            if (shutdown(handle, ShutdownBoth) == 0) return (null, Marshal.GetLastSystemError());

            var handles = new List<WinDivertHandleInfo>();
            var packet = new byte[MaxPacket];
            var address = stackalloc byte[AddressSize];
            fixed (byte* p = packet)
            {
                uint length;
                while (recv(handle, p, MaxPacket, &length, address) != 0)
                {
                    if (Parse(new ReadOnlySpan<byte>(address, AddressSize)) is { } info) handles.Add(info);
                }
            }
            var error = Marshal.GetLastSystemError();
            return error == ErrorNoData ? (handles, 0) : (null, error);
        }
        finally
        {
            close(handle);
        }
    }
}
