namespace EngelsizDPI.Core;

/// <param name="Choice">Kullanılacak yöntem; hiçbiri site açmadıysa ya da arama yarıda kaldıysa mevcut yöntem.</param>
/// <param name="AnyOpened">Yöntemlerden en az biri en az bir site açtı.</param>
/// <param name="EngineFailed">Motor başlatılamadığı için arama yarıda kaldı; bu, yöntemler hakkında bir şey söylemez.</param>
/// <param name="NeedsReconnect">Motor şu an <paramref name="Choice"/> ile çalışmıyor, onunla yeniden bağlanılmalı.</param>
public sealed record MethodSearchResult(BypassProfile Choice, bool AnyOpened, bool EngineFailed, bool NeedsReconnect);

/// <summary>Otomatik bul'un karar mantığı (yan etkisiz; test edilebilsin diye arayüzden ayrı).</summary>
public static class MethodFinder
{
    /// <summary>
    /// Yöntemleri sırayla dener, bütün siteleri açan ilkinde durur, yoksa en çok site açanı seçer. Eşitlikte mevcut
    /// yöntem korunur. Hiçbiri site açmadıysa sorun büyük ihtimalle yöntemde değildir (internet, motor, operatör
    /// kesintisi); çalışan bir yöntem yerine listenin ilk sırasındaki seçilmesin diye mevcut yöntem değiştirilmez.
    /// </summary>
    /// <param name="siteCount">Test edilen site sayısı.</param>
    /// <param name="tryMethod">
    /// Verilen sıradaki yöntemle bağlanır; açılan site sayısını, motor başlatılamadıysa negatif sayı döner.
    /// </param>
    public static async Task<MethodSearchResult> FindAsync(
        IReadOnlyList<BypassProfile> methods, BypassProfile current, int siteCount, Func<int, Task<int>> tryMethod)
    {
        var best = current;
        BypassProfile? running = null;
        var bestScore = 0;

        for (var i = 0; i < methods.Count; i++)
        {
            var score = await tryMethod(i);
            if (score < 0)
            {
                // Motor bir yöntemle açılmıyorsa ötekilerle de açılmaz; hepsini denemek yalnızca zaman kaybettirir.
                // Kalan yöntemler (belki mevcut olan da) denenmediği için seçim değiştirilmez. Az önce çalışan bir
                // motor varsa mevcut yöntemle bir kez daha denenir, yoksa hata ekranda kalır.
                return new(current, bestScore > 0, EngineFailed: true, NeedsReconnect: running is not null);
            }
            running = methods[i];
            if (score > bestScore || (score == bestScore && score > 0 && running == current)) (best, bestScore) = (running, score);
            if (score >= siteCount) break;
        }

        return new(best, bestScore > 0, EngineFailed: false, NeedsReconnect: best != running);
    }
}
