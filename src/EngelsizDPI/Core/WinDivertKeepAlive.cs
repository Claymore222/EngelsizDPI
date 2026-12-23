using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace EngelsizDPI.Core;

/// <summary>
/// WinDivert sürücüsüne hiçbir paket yakalamayan ("false" filtreli) bir handle tutar.
///
/// Neden: WinDivert, son handle kapandığında sürücüyü kaldırır ve bu birkaç saniye sürer. O arada yeniden
/// açılmaya çalışılırsa hata 1058 (servis devre dışı) ya da 1072 (silinmek üzere) alınır; GoodbyeDPI bu
/// durumda 20 saniye bekleyip kapanır. Otomatik bul ve ayar değişikliklerinde GoodbyeDPI art arda yeniden
/// başlatıldığı için bu boşluğa düşüyordu. Biz handle'ı tuttuğumuz sürece sürücü yüklü kalır.
///
/// Ayrıca sürücü hiç açılamıyorsa gerçek Windows hata kodunu anında öğrenmemizi sağlar (GoodbyeDPI'ın
/// hata çıktısı tamponlandığı için ancak 20 saniye sonra görünür). Bu handle Windows'un ağ filtrelerine (WFP) hiçbir
/// şey eklemediği için, açılması GoodbyeDPI'ın filtresinin de açılacağını göstermez; onu
/// <see cref="WaitForFilterAsync"/> denetler.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WinDivertKeepAlive : IDisposable
{
    /// <summary>WFP: "nesne kullanımda" (FWP_E_IN_USE, 0x8032000A).</summary>
    internal const int FilterInUse = unchecked((int)0x8032000A);

    /// <summary>Sürücü kaldırılırken alınan, kısa süre sonra kendiliğinden düzelen hatalar.</summary>
    private static readonly int[] TransientErrors = [1058, 1060, 1072];

    private IntPtr _lib;
    private IntPtr _handle;
    private unsafe delegate* unmanaged<IntPtr, int> _close;
    private bool _listHung;

    public bool IsOpen => _handle != IntPtr.Zero;

    /// <summary>
    /// Handle zaten açıksa hemen döner. Değilse sürücüyü açmayı dener; geçici hatalarda <paramref name="timeout"/>
    /// boyunca yeniden dener. Başarıda null, başarısızlıkta Windows hata kodunu döner.
    /// </summary>
    public async Task<int?> EnsureOpenAsync(string engineDir, TimeSpan timeout, CancellationToken ct = default)
    {
        if (IsOpen) return null;

        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var error = TryOpen(engineDir);
            if (error is null) return null;
            if (!TransientErrors.Contains(error.Value) || DateTime.UtcNow >= deadline) return error;
            Log.Write($"WinDivert henüz hazır değil (hata {error}), yeniden deneniyor");
            await Task.Delay(500, ct);
        }
    }

    /// <summary>
    /// GoodbyeDPI'ın ana filtresi açılana kadar bekler. Filtre süre dolana ya da süreç kapanana kadar açılmadıysa
    /// <see cref="FilterState.Missing"/> döner. Sürücü sorgulanamıyorsa <see cref="FilterState.Unknown"/> döner;
    /// çağıran bunu hata saymamalı, yoksa çalışan bir bağlantı boşuna kesilir.
    /// </summary>
    public async Task<FilterState> WaitForFilterAsync(Process engine, TimeSpan timeout, CancellationToken ct = default)
    {
        if (!IsOpen || _listHung) return FilterState.Unknown;

        var lib = _lib;
        var pid = (uint)engine.Id;
        var deadline = DateTime.UtcNow + timeout;
        var seen = false;
        while (true)
        {
            FilterState state;
            try
            {
                state = await Task.Run(() => WinDivertHandles.GetState(lib, pid), ct).WaitAsync(TimeSpan.FromSeconds(3), ct);
            }
            catch (TimeoutException)
            {
                Log.Write("WinDivert handle listesi yanıt vermedi; filtre denetimi atlanıyor");
                _listHung = true;
                return FilterState.Unknown;
            }
            if (state == FilterState.Unknown) return state;

            // Sürücü "açıldı" olayını filtreyi eklemeden hemen önce bildirir; ekleme başarısızsa handle birazdan
            // kapanır. Bu yüzden iki kez üst üste görülmesi beklenir.
            if (state == FilterState.Open && seen) return state;
            seen = state == FilterState.Open;

            if (engine.HasExited || (!seen && DateTime.UtcNow >= deadline)) return FilterState.Missing;
            await Task.Delay(250, ct);
        }
    }

    /// <summary>
    /// GoodbyeDPI'ınkine benzer, gerçekten ağ filtresi ekleyen bir handle'ı açıp kapatarak Windows'un hata kodunu
    /// öğrenir. Yalnızca izler (SNIFF), trafiği değiştirmez. Sorunsuz açılırsa null.
    /// </summary>
    public unsafe int? ProbeFilter()
    {
        var (handle, error) = Open("tcp.DstPort == 1\0"u8);
        if (error is null) _close(handle);
        return error;
    }

    private unsafe int? TryOpen(string engineDir)
    {
        if (_lib == IntPtr.Zero)
        {
            _lib = NativeLibrary.Load(Path.Combine(engineDir, "WinDivert.dll"));
            _close = (delegate* unmanaged<IntPtr, int>)NativeLibrary.GetExport(_lib, "WinDivertClose");
        }
        var (handle, error) = Open("false\0"u8);
        if (error is null) _handle = handle;
        return error;
    }

    private unsafe (IntPtr Handle, int? Error) Open(ReadOnlySpan<byte> filter)
    {
        var open = (delegate* unmanaged<byte*, uint, short, ulong, IntPtr>)NativeLibrary.GetExport(_lib, "WinDivertOpen");

        IntPtr handle;
        fixed (byte* f = filter)
        {
            Marshal.SetLastSystemError(0);
            handle = open(f, WinDivertHandles.LayerNetwork, 0, WinDivertHandles.FlagSniff | WinDivertHandles.FlagRecvOnly);
        }
        var error = Marshal.GetLastSystemError();

        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return (IntPtr.Zero, error == 0 ? -1 : error);
        return (handle, null);
    }

    public unsafe void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            _close(_handle);
            _handle = IntPtr.Zero;
        }
        // Yanıt vermeyen bir sorgu hâlâ DLL'in içinde olabilir; o zaman DLL bellekte bırakılır.
        if (_lib != IntPtr.Zero && !_listHung)
        {
            NativeLibrary.Free(_lib);
            _lib = IntPtr.Zero;
        }
    }

    /// <summary>WinDivert hata kodları için kullanıcıya gösterilecek açıklama.</summary>
    public static string Describe(int code) => code switch
    {
        2 or 3 => "WinDivert sürücü dosyası bulunamadı. Antivirüs programınız silmiş olabilir; " +
                  $"\"{AppPaths.EngineDir}\" klasörünü antivirüs istisnalarına ekleyin.",
        5 => "Yönetici izni yok. EngelsizDPI'ı yönetici olarak çalıştırın.",
        577 => "Windows sürücü imzasını doğrulayamadı. Bir antivirüs (ör. Kaspersky) WinDivert'i engelliyor olabilir.",
        654 => "Önceki WinDivert sürücüsü tam kaldırılamadı. Bilgisayarı yeniden başlatıp tekrar deneyin.",
        1058 or 1060 or 1072 => "Önceki WinDivert sürücüsü hâlâ kaldırılıyor. Birkaç saniye sonra tekrar deneyin; " +
                                "düzelmezse bilgisayarı yeniden başlatın.",
        1275 => "WinDivert sürücüsü engellendi. Başka sürümde bir WinDivert yüklü olabilir (bilgisayarı yeniden " +
                "başlatın) ya da antivirüs / Windows 'Bellek bütünlüğü' ayarı sürücüyü engelliyor olabilir.",
        FilterInUse => "Windows ağ filtresi açılamadı (nesne kullanımda). Bilgisayarı yeniden başlatın; uygulamayı " +
                       "kapatıp açmak çoğunlukla yetmez.",
        1753 => "Windows 'Temel Filtreleme Altyapısı' (BFE) servisi çalışmıyor.",
        _ => $"WinDivert sürücüsü açılamadı: {new Win32Exception(code).Message}",
    };

    /// <summary>Hata kodunu Windows belgelerinde arandığı biçimde yazar: küçük kodlar onluk, HRESULT'lar onaltılık.</summary>
    public static string FormatCode(int code) => code < 0 ? $"0x{code:X8}" : code.ToString();
}
