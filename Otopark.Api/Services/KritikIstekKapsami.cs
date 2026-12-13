namespace Otopark.Api.Services;

/// <summary>
/// BARIYER-KRITIK ISTEK KAPSAMI (14.12.2026).
///
/// Saha (Kayseri): "Sunucu baglantisi koptugunda exe plakayi okuyor fakat bariyeri acmiyor."
/// Dashboard'in tek HttpClient'i 30 sn zaman asimi kullaniyor; sunucu yanit vermeyince arac
/// bariyerde her istek icin 30 sn bekliyordu. Ayni HttpClient rapor/liste gibi UZUN sureli
/// isleri de tasidigi icin genel zaman asimi KISALTILAMAZ.
///
/// Cozum: giris/cikis akisi bariyer kararina kadar bir kapsam acar
///     using var kritik = KritikIstekKapsami.Baslat(System.TimeSpan.FromSeconds(8));
/// Kapsam AsyncLocal ile akisa baglidir; bu akistan (ve icinden cagrilan yardimci metotlardan)
/// giden HER istek KritikZamanAsimiHandler sayesinde en cok o kadar bekler. Kapsam disindaki
/// istekler (rapor, liste, yukleme) eskisi gibi 30 sn bekler.
///
/// Kapsam ayrica SUNUCU ARIZALARINI sayar (istisna, zaman asimi, HTTP 5xx). Servis metotlari
/// hatalari cogu yerde yutup "kayitli degil / abone degil / 0" gibi degerlere ceviriyor;
/// cagiran bu sayac sayesinde "is kurali reddi" ile "sunucu arizasi"ni ayirt eder.
/// </summary>
public sealed class KritikIstekKapsami : IDisposable
{
    private static readonly AsyncLocal<KritikIstekKapsami?> _aktif = new();

    /// <summary>Su anki akisin kapsami (yoksa null).</summary>
    public static KritikIstekKapsami? Aktif => _aktif.Value;

    private readonly KritikIstekKapsami? _onceki;
    private bool _kapandi;
    private int _arizaSayisi;

    /// <summary>Kapsamdaki her istegin en uzun bekleme suresi.</summary>
    public System.TimeSpan ZamanAsimi { get; }

    /// <summary>Kapsam boyunca gorulen sunucu arizasi sayisi (istisna, zaman asimi, HTTP 5xx).</summary>
    public int ArizaSayisi => Volatile.Read(ref _arizaSayisi);

    /// <summary>Son arizanin kisa aciklamasi ("HTTP 500", "zaman aşımı", "ağ hatası").</summary>
    public string? SonHata { get; private set; }

    private KritikIstekKapsami(System.TimeSpan zamanAsimi)
    {
        ZamanAsimi = zamanAsimi;
        _onceki = _aktif.Value;
        _aktif.Value = this;
    }

    public static KritikIstekKapsami Baslat(System.TimeSpan zamanAsimi) => new(zamanAsimi);

    internal void YanitKaydet(int httpKodu)
    {
        if (httpKodu < 500) return;
        SonHata = $"HTTP {httpKodu}";
        Interlocked.Increment(ref _arizaSayisi);
    }

    internal void HataKaydet(Exception ex)
    {
        SonHata = ex is OperationCanceledException || ex is TimeoutException ? "zaman aşımı"
                : ex is HttpRequestException ? "ağ hatası"
                : ex.GetType().Name;
        Interlocked.Increment(ref _arizaSayisi);
    }

    /// <summary>Kapsami kapatir; birden fazla cagrilabilir. Sonraki istekler varsayilan sureyle gider.</summary>
    public void Dispose()
    {
        if (_kapandi) return;
        _kapandi = true;
        if (ReferenceEquals(_aktif.Value, this)) _aktif.Value = _onceki;
    }
}

/// <summary>
/// KritikIstekKapsami icin HttpClient ara katmani (14.12.2026). Kapsam yoksa istek AYNEN gecer;
/// varsa istek kapsamin suresiyle sinirlanir ve ariza (istisna / HTTP 5xx) kapsama yazilir.
/// Zaman asiminda HttpClient TaskCanceledException firlatir (BaglantiDurumu.AgHatasiMi bunu tanir).
/// </summary>
public sealed class KritikZamanAsimiHandler : DelegatingHandler
{
    public KritikZamanAsimiHandler(HttpMessageHandler icHandler) : base(icHandler) { }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var kapsam = KritikIstekKapsami.Aktif;
        if (kapsam == null)
            return await base.SendAsync(request, cancellationToken);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(kapsam.ZamanAsimi);
        try
        {
            var yanit = await base.SendAsync(request, cts.Token);
            kapsam.YanitKaydet((int)yanit.StatusCode);
            return yanit;
        }
        catch (Exception ex)
        {
            kapsam.HataKaydet(ex);
            throw;
        }
    }
}
