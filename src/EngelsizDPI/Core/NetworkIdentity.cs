using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace EngelsizDPI.Core;

/// <summary>
/// Bağlı olunan ağın Windows'taki kimliği (Ağ Listesi Yöneticisi'nin verdiği rastgele GUID). Wi-Fi adı (SSID) bilerek
/// kullanılmaz: yeni Windows 11 sürümleri onun için konum izni ister. Kimlik yalnızca ayar dosyasında durur, günlüğe
/// ve sorun bildirimine yazılmaz.
/// </summary>
public static class NetworkIdentity
{
    /// <summary>Kimlik; ağ yoksa ya da okunamıyorsa null.</summary>
    public static string? Current()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            return Read();
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            Log.Write("Ağ kimliği okunamadı: " + e.Message);
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? Read()
    {
        var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"))!;
        var manager = (INetworkListManager)Activator.CreateInstance(type)!;
        try
        {
            const int connected = 1;
            var networks = manager.GetNetworks(connected);
            var ids = new List<string>();
            while (networks.Next(1, out var network, out var fetched) == 0 && fetched == 1)
            {
                // Sanal bağdaştırıcılar (Hyper-V, oyun VPN'leri) internete çıkmadıkları için sayılmaz.
                if (network.IsConnectedToInternet) ids.Add(network.GetNetworkId().ToString("N"));
                Marshal.ReleaseComObject(network);
            }
            // Aynı anda kablo ve Wi-Fi bağlı olabilir; birleşim de her seferinde aynı çıkar.
            return ids.Count == 0 ? null : string.Join('+', ids.Order());
        }
        finally
        {
            Marshal.ReleaseComObject(manager);
        }
    }

    // netlistmgr.h; yalnızca kullanılan yöntemler ve onlardan öncekiler (sıra önemlidir).
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager
    {
        IEnumNetworks GetNetworks(int flags);
    }

    [ComImport, Guid("DCB00003-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IEnumNetworks
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object NewEnum();
        [PreserveSig] int Next(uint count, out INetwork network, out uint fetched);
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
        void SetName([MarshalAs(UnmanagedType.BStr)] string name);
        [return: MarshalAs(UnmanagedType.BStr)] string GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.BStr)] string description);
        Guid GetNetworkId();
        int GetDomainType();
        [return: MarshalAs(UnmanagedType.IUnknown)] object GetNetworkConnections();
        void GetTimeCreatedAndConnected(out uint lowCreated, out uint highCreated, out uint lowConnected, out uint highConnected);
        bool IsConnectedToInternet { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
    }
}
