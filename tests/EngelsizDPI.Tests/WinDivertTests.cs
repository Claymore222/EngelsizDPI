using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using EngelsizDPI.Core;
using Xunit;

namespace EngelsizDPI.Tests;

[SupportedOSPlatform("windows")]
public class WinDivertTests
{
    private const uint Own = 100, Engine = 200;
    private const ulong Drop = 0x2, SniffRecvOnly = 0x5;

    private static readonly WinDivertHandleInfo KeepAlive = new(Own, 0, SniffRecvOnly);

    private static byte[] Address(byte @event, uint pid, uint layer, ulong flags)
    {
        // windivert.h 2.2 WINDIVERT_ADDRESS: Timestamp(8) Layer:8 Event:8 ... Reserved2(4) | Reflect{ Timestamp(8) Pid(4) Layer(4) Flags(8) Priority(2) }
        var a = new byte[80];
        a[8] = 4; // Olayın geldiği katman: REFLECT
        a[9] = @event;
        BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(24), pid);
        BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(28), layer);
        BinaryPrimitives.WriteUInt64LittleEndian(a.AsSpan(32), flags);
        return a;
    }

    [Fact]
    public void Parses_open_event()
    {
        Assert.Equal(new WinDivertHandleInfo(4321, 0, 0x5), WinDivertHandles.Parse(Address(8, 4321, 0, 0x5)));
    }

    [Fact]
    public void Ignores_close_event_and_short_buffer()
    {
        Assert.Null(WinDivertHandles.Parse(Address(9, 4321, 0, 0)));
        Assert.Null(WinDivertHandles.Parse(new byte[79]));
    }

    [Fact]
    public void Main_filter_of_engine_means_open() =>
        Assert.Equal(FilterState.Open, WinDivertHandles.Evaluate([KeepAlive, new(Engine, 0, 0)], Own, Engine));

    [Fact]
    public void Missing_when_engine_has_no_handle() =>
        Assert.Equal(FilterState.Missing, WinDivertHandles.Evaluate([KeepAlive, new(300, 0, 0)], Own, Engine));

    /// <summary>-9 yönteminde QUIC engeli ayrı bir filtredir; onun açılması ana filtrenin açıldığını göstermez.</summary>
    [Fact]
    public void Quic_drop_filter_alone_is_not_enough() =>
        Assert.Equal(FilterState.Missing, WinDivertHandles.Evaluate([KeepAlive, new(Engine, 0, Drop)], Own, Engine));

    /// <summary>Kendi handle'ımızı bile göstermeyen liste güvenilmezdir; çalışan motor boşuna durdurulmamalı.</summary>
    [Fact]
    public void Unknown_when_own_handle_is_not_listed()
    {
        Assert.Equal(FilterState.Unknown, WinDivertHandles.Evaluate([], Own, Engine));
        Assert.Equal(FilterState.Unknown, WinDivertHandles.Evaluate([new(300, 0, 0)], Own, Engine));
    }

    /// <summary>
    /// Gömülü WinDivert.dll ile gerçek çağrı. Yönetici olmadan "erişim reddedildi", sürücü yüklü değilse "servis yok"
    /// alınır; yönetici olarak çalışsa da bu süreç handle tutmadığı için sonuç hep Unknown'dır. Sürücü yüklenmez.
    /// </summary>
    [Fact]
    public void Failed_query_never_reports_missing_filter()
    {
        var dir = Directory.CreateTempSubdirectory("engelsizdpi-windivert-").FullName;
        var dll = Path.Combine(dir, "WinDivert.dll");
        using (var source = typeof(GoodbyeDpiEngine).Assembly.GetManifestResourceStream("engine.win-x64.WinDivert.dll")!)
        using (var target = File.Create(dll))
            source.CopyTo(target);

        var lib = NativeLibrary.Load(dll);
        try
        {
            Assert.Equal(FilterState.Unknown, WinDivertHandles.GetState(lib, Engine));
        }
        finally
        {
            NativeLibrary.Free(lib);
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Describes_filter_in_use_error()
    {
        const int code = -2144206838; // Günlükteki "Error opening filter" değeri
        Assert.Equal("0x8032000A", WinDivertKeepAlive.FormatCode(code));
        Assert.Contains("yeniden başlatın", WinDivertKeepAlive.Describe(code));
        Assert.Equal("1058", WinDivertKeepAlive.FormatCode(1058));
    }
}
