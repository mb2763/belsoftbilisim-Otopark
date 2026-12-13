using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Otopark.Core.Offline;

/// <summary>
/// ÇEVRİMDIŞI İŞLEM KUYRUĞU (20.09.2026). Bkz. PLAN_OFFLINE_CALISMA.md Bölüm 4, 7.4.
///
/// K1: Ekle() kalemi SQLite'a WAL+FULL senkron ile YAZAR ve TAMAMLANDIKTAN SONRA döner —
/// çağıran taraf (bariyer açma) bu satırdan sonrasını çalıştırmalıdır.
/// K3: sıra sira_no ile korunur; bagli_islem_no TAMAM olmadan bir kalem gönderilmez.
/// K5: TAMAM/RED hiçbir satır silinmez (bu tablo yerelde de kalıcıdır; sunucudaki
///     OFFLINE_ISLEM ile birlikte çift kayıt sağlar).
/// </summary>
public sealed class IslemKuyrugu
{
    private readonly YerelDepo _depo;
    private readonly SahaOfflineClient _client;
    private readonly string _cihazId;
    private readonly Action<string, string>? _olayLogu;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public IslemKuyrugu(YerelDepo depo, SahaOfflineClient client, string cihazId, Action<string, string>? olayLogu = null)
    {
        _depo = depo;
        _client = client;
        _cihazId = cihazId;
        _olayLogu = olayLogu;
    }

    /// <summary>Yeni kalem ekler ve İşlem numarasını döner. Diskte kalıcı olmadan DÖNMEZ.</summary>
    public string Ekle(string tur, string plaka, long companyId, long zoneId, long kullaniciId, DateTime olayZamani,
                        object govde, string? yerelGirisId = null, string? bagliIslemNo = null, string kaynak = "MASAUSTU")
    {
        var islemNo = Guid.NewGuid().ToString("N");
        var simdi = DateTime.Now;

        using var con = _depo.YeniBaglanti();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"INSERT INTO islem_kuyrugu
            (islem_no, tur, plaka, yerel_giris_id, bagli_islem_no, olay_zamani, olay_zamani_duzeltilmis,
             kaynak, cihaz_id, kullanici_id, company_id, zone_id, govde_json, durum, olusturma)
            VALUES ($no,$tur,$plaka,$ygid,$bagli,$oz,$ozd,$kaynak,$cid,$kid,$comp,$zone,$govde,'BEKLIYOR',$olz)";
        cmd.Parameters.AddWithValue("$no", islemNo);
        cmd.Parameters.AddWithValue("$tur", tur);
        cmd.Parameters.AddWithValue("$plaka", plaka);
        cmd.Parameters.AddWithValue("$ygid", (object?)yerelGirisId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$bagli", (object?)bagliIslemNo ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$oz", olayZamani.ToString("O"));
        cmd.Parameters.AddWithValue("$ozd", olayZamani.ToString("O")); // saat kayması düzeltmesi Faz sonrası eklenebilir (K8 metni)
        cmd.Parameters.AddWithValue("$kaynak", kaynak);
        cmd.Parameters.AddWithValue("$cid", _cihazId);
        cmd.Parameters.AddWithValue("$kid", kullaniciId);
        cmd.Parameters.AddWithValue("$comp", companyId);
        cmd.Parameters.AddWithValue("$zone", zoneId);
        cmd.Parameters.AddWithValue("$govde", JsonSerializer.Serialize(govde));
        cmd.ExecuteNonQuery();

        _depo.OlayYaz("KUYRUK_EKLE", $"{tur} {plaka} islemNo={islemNo}");
        return islemNo;
    }

    public int BekleyenSayisi() => Say("BEKLIYOR");
    public int RedSayisi() => Say("RED");

    private int Say(string durum)
    {
        using var con = _depo.YeniBaglanti();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM islem_kuyrugu WHERE durum=$d";
        cmd.Parameters.AddWithValue("$d", durum);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public DateTime? EnEskiBekleyenTarihi()
    {
        using var con = _depo.YeniBaglanti();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT MIN(olusturma) FROM islem_kuyrugu WHERE durum='BEKLIYOR'";
        var s = cmd.ExecuteScalar() as string;
        return s == null ? null : DateTime.Parse(s);
    }

    public sealed class BekleyenSatir { public string IslemNo = ""; public string Tur = ""; public string Plaka = ""; public string? YerelGirisId; public string? BagliIslemNo; public string GovdeJson = ""; public DateTime OlayZamani; public long CompanyId; public long ZoneId; public long KullaniciId; public string Kaynak = ""; }

    /// <summary>
    /// SIRA + BAĞIMLILIK GÖZETEREK gönderilebilecek kalemleri döner (en fazla adet kadar).
    /// bagli_islem_no dolu ve o kalem henüz TAMAM değilse bu kalem ATLANIR (K3).
    /// </summary>
    public List<BekleyenSatir> GonderilecekleriGetir(int adet)
    {
        var sonuc = new List<BekleyenSatir>();
        using var con = _depo.YeniBaglanti();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"SELECT islem_no, tur, plaka, yerel_giris_id, bagli_islem_no, govde_json, olay_zamani, company_id, zone_id, kullanici_id, kaynak
                             FROM islem_kuyrugu WHERE durum='BEKLIYOR' ORDER BY sira_no ASC, rowid ASC";
        using var r = cmd.ExecuteReader();
        while (r.Read() && sonuc.Count < adet)
        {
            var bagli = r.IsDBNull(4) ? null : r.GetString(4);
            if (!string.IsNullOrEmpty(bagli) && !BagliTamamMi(con, bagli)) continue;

            sonuc.Add(new BekleyenSatir
            {
                IslemNo = r.GetString(0),
                Tur = r.GetString(1),
                Plaka = r.GetString(2),
                YerelGirisId = r.IsDBNull(3) ? null : r.GetString(3),
                BagliIslemNo = bagli,
                GovdeJson = r.GetString(5),
                OlayZamani = DateTime.Parse(r.GetString(6)),
                CompanyId = r.GetInt64(7),
                ZoneId = r.GetInt64(8),
                KullaniciId = r.GetInt64(9),
                Kaynak = r.GetString(10)
            });
        }
        return sonuc;
    }

    private bool BagliTamamMi(SqliteConnection con, string bagliIslemNo)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT durum FROM islem_kuyrugu WHERE islem_no=$n";
        cmd.Parameters.AddWithValue("$n", bagliIslemNo);
        var durum = cmd.ExecuteScalar() as string;
        return durum == "TAMAM";
    }

    private void DurumGuncelle(string islemNo, string durum, string? mesaj, long? sunucuEntryId, string? sunucuYanitiJson)
    {
        using var con = _depo.YeniBaglanti();
        using var cmd = con.CreateCommand();
        cmd.CommandText = @"UPDATE islem_kuyrugu SET durum=$d, son_hata=$h, sunucu_entry_id=$se, sunucu_yaniti_json=$sy,
                             son_deneme=$sd, deneme=deneme+1, tamamlanma=CASE WHEN $d IN ('TAMAM','RED') THEN $sd ELSE tamamlanma END
                             WHERE islem_no=$n";
        cmd.Parameters.AddWithValue("$d", durum);
        cmd.Parameters.AddWithValue("$h", (object?)mesaj ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$se", (object?)sunucuEntryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sy", (object?)sunucuYanitiJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sd", DateTime.Now.ToString("O"));
        cmd.Parameters.AddWithValue("$n", islemNo);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Bir GİRİŞ kaleminin sunucu giriş kimliğini yerel_giris_id üzerinden bulur (KAPALI_CIKIS/BORC_ODEME için).</summary>
    public long? SunucuEntryIdBul(string yerelGirisId)
    {
        using var con = _depo.YeniBaglanti();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT sunucu_entry_id FROM islem_kuyrugu WHERE yerel_giris_id=$g AND tur='GIRIS' AND durum='TAMAM' AND sunucu_entry_id IS NOT NULL ORDER BY rowid DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$g", yerelGirisId);
        var v = cmd.ExecuteScalar();
        return v == null || v is DBNull ? null : Convert.ToInt64(v);
    }

    /// <summary>
    /// Sunucuya bağlıyken çağrılır: gönderilebilecek kalemleri (K3 sırasıyla) sunucuya iletir.
    /// Döner: gönderilen kalem sayısı (0 ise kuyruk boş demektir).
    /// </summary>
    public async Task<int> SenkronizeEtAsync(CancellationToken ct = default)
    {
        var kalemler = GonderilecekleriGetir(20);
        if (kalemler.Count == 0) return 0;

        var istek = new OfflineSenkronIstek
        {
            CihazId = _cihazId,
            Kalemler = kalemler.Select(k => new OfflineIslemKalemi
            {
                IslemNo = k.IslemNo,
                Tur = k.Tur,
                OlayZamani = k.OlayZamani,
                OlayZamaniDuzeltilmis = k.OlayZamani,
                Kaynak = k.Kaynak,
                CihazId = _cihazId,
                KullaniciId = k.KullaniciId,
                CompanyId = k.CompanyId,
                ZoneId = k.ZoneId,
                Plaka = k.Plaka,
                YerelGirisId = k.YerelGirisId,
                BagliIslemNo = k.BagliIslemNo,
                GovdeJson = k.GovdeJson
            }).ToList()
        };

        var yanit = await _client.SenkronAsync(istek, ct);
        if (yanit == null)
        {
            _olayLogu?.Invoke("SENKRON_HATA", "Sunucudan yanıt alınamadı; kalemler BEKLIYOR kalıyor.");
            return 0;
        }

        foreach (var sonuc in yanit.Sonuclar)
        {
            var yaniJson = JsonSerializer.Serialize(sonuc);
            DurumGuncelle(sonuc.IslemNo, sonuc.Durum, sonuc.Mesaj, sonuc.SunucuEntryId, yaniJson);
            _olayLogu?.Invoke("SENKRON_SONUC", $"{sonuc.IslemNo} -> {sonuc.Durum} {sonuc.Mesaj}");
        }

        return kalemler.Count;
    }

    /// <summary>ASKIDA bir kalem icin en fazla deneme/kontrol sayisi (sonra panelde elle cozulur).</summary>
    private const int ASKIDA_AZAMI_DENEME = 8;

    /// <summary>
    /// ASKIDA KALEMLERI YENIDEN KUYRUGA ALMA (14.12.2026).
    ///
    /// Sunucu bir kalemi ASKIDA dondugunde (KAPALI_CIKIS / NOT / GIRIS_IPTAL icin girisin sunucu
    /// kimligi o an bulunamadi) kalem bu cihazdan bir daha HIC gonderilmiyordu
    /// (GonderilecekleriGetir yalniz BEKLIYOR okur); cikis kaydi sunucuda acik kaliyordu.
    ///
    /// SUNUCU IDEMPOTENCY'SI (K2) - AYNI NUMARAYLA TEKRAR GONDERMEK ISE YARAMAZ: sunucu ayni
    /// ISLEM_NO'yu YENIDEN ISLEMEZ, kayitli ASKIDA sonucunu aynen doner. Bu yuzden kalem YENI bir
    /// islem numarasiyla kopyalanir ve eksik olan girisin sunucu kimligi (EntryId) YEREL eslemeden
    /// (GIRIS kaleminin TAMAM yanitindaki sunucu_entry_id) govdeye eklenir. Eski satir silinmez,
    /// durumu 'YENILENDI' olur (K5). ASKIDA sonucunda sunucuda HICBIR yazim yapilmadigi icin yeni
    /// numara mukerrer kayit uretmez; KAPALI_CIKIS ayrica "AlreadyExited" ile korunur.
    ///
    /// Esleme henuz yoksa gonderilmez (ayni sebeple yine ASKIDA donerdi, panelin "elle coz"
    /// listesini doldururdu); yalnizca bir sonraki kontrol zamani ertelenir.
    ///
    /// GERI CEKILME: 5 dk, 10 dk, 20 dk ... en cok 6 saat; ASKIDA_AZAMI_DENEME'den sonra birakilir.
    /// Yalniz yerel SQLite okur/yazar (ag yok); senkron dongusunden her turda guvenle cagrilabilir.
    /// Doner: yeniden kuyruga alinan kalem sayisi.
    /// </summary>
    public int AskidakileriYenidenKuyrugaAl(int adet = 5)
    {
        var simdi = DateTime.Now;
        var adaylar = new List<(string IslemNo, string Tur, string Plaka, string? Ygid, string Govde, int Deneme, DateTime Kapi)>();

        using var con = _depo.YeniBaglanti();
        using (var cmd = con.CreateCommand())
        {
            cmd.CommandText = @"SELECT islem_no, tur, plaka, yerel_giris_id, govde_json, COALESCE(deneme,0), son_deneme, sonraki_deneme
                                 FROM islem_kuyrugu
                                 WHERE durum='ASKIDA' AND tur IN ('KAPALI_CIKIS','NOT','GIRIS_IPTAL') AND COALESCE(deneme,0) < $azami
                                 ORDER BY rowid ASC";
            cmd.Parameters.AddWithValue("$azami", ASKIDA_AZAMI_DENEME);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                int deneme = r.GetInt32(5);
                // Bozuk/bos zaman damgasi kalemi kilitlemesin: okunamayan zaman "hemen uygun" sayilir.
                DateTime? sonDeneme = !r.IsDBNull(6) && DateTime.TryParse(r.GetString(6), out var sd) ? sd : null;
                DateTime? sonraki = !r.IsDBNull(7) && DateTime.TryParse(r.GetString(7), out var sn) ? sn : null;
                var kapi = sonraki ?? sonDeneme?.Add(AskidaBekleme(deneme)) ?? simdi;
                if (kapi > simdi) continue;

                adaylar.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                             r.GetString(4), deneme, kapi));
                if (adaylar.Count >= adet) break;
            }
        }

        int alinan = 0;
        foreach (var a in adaylar)
        {
            try
            {
                // Govdede EntryId zaten varsa sunucu onu dogrudan kullanirdi; ASKIDA baska sebepten.
                // Esleme yoksa ayni sebeple yine ASKIDA doner. Iki durumda da yalniz ertelenir.
                var govde = System.Text.Json.Nodes.JsonNode.Parse(a.Govde) as System.Text.Json.Nodes.JsonObject;
                bool entryIdVar = govde != null && govde.Any(p =>
                    string.Equals(p.Key, "EntryId", StringComparison.OrdinalIgnoreCase) &&
                    p.Value != null && p.Value.GetValueKind() == JsonValueKind.Number && p.Value.GetValue<long>() > 0);
                long? sunucuEntryId = string.IsNullOrEmpty(a.Ygid) ? null : SunucuEntryIdBul(a.Ygid);

                if (govde == null || entryIdVar || sunucuEntryId is not > 0)
                {
                    using var ert = con.CreateCommand();
                    ert.CommandText = "UPDATE islem_kuyrugu SET deneme=COALESCE(deneme,0)+1, sonraki_deneme=$s WHERE islem_no=$n";
                    ert.Parameters.AddWithValue("$s", simdi.Add(AskidaBekleme(a.Deneme + 1)).ToString("O"));
                    ert.Parameters.AddWithValue("$n", a.IslemNo);
                    ert.ExecuteNonQuery();
                    continue;
                }

                foreach (var anahtar in govde.Where(p => string.Equals(p.Key, "EntryId", StringComparison.OrdinalIgnoreCase))
                                             .Select(p => p.Key).ToList())
                    govde.Remove(anahtar);
                govde["EntryId"] = sunucuEntryId.Value;

                var yeniNo = Guid.NewGuid().ToString("N");
                using var tx = con.BeginTransaction();
                using (var ekle = con.CreateCommand())
                {
                    ekle.Transaction = tx;
                    ekle.CommandText = @"INSERT INTO islem_kuyrugu
                        (islem_no, tur, plaka, yerel_giris_id, bagli_islem_no, olay_zamani, olay_zamani_duzeltilmis,
                         kaynak, cihaz_id, kullanici_id, company_id, zone_id, govde_json, durum, deneme, son_hata, olusturma)
                        SELECT $yeni, tur, plaka, yerel_giris_id, bagli_islem_no, olay_zamani, olay_zamani_duzeltilmis,
                               kaynak, cihaz_id, kullanici_id, company_id, zone_id, $govde, 'BEKLIYOR', deneme, $not, $olz
                        FROM islem_kuyrugu WHERE islem_no=$eski;
                        UPDATE islem_kuyrugu SET durum='YENILENDI', tamamlanma=$olz,
                               son_hata=COALESCE(son_hata,'') || $ek WHERE islem_no=$eski;
                        UPDATE islem_kuyrugu SET bagli_islem_no=$yeni WHERE bagli_islem_no=$eski AND durum='BEKLIYOR';";
                    ekle.Parameters.AddWithValue("$yeni", yeniNo);
                    ekle.Parameters.AddWithValue("$eski", a.IslemNo);
                    ekle.Parameters.AddWithValue("$govde", govde.ToJsonString());
                    ekle.Parameters.AddWithValue("$not", $"ASKIDA yeniden: eski islem_no={a.IslemNo}, EntryId={sunucuEntryId.Value} yerel eslemeden eklendi");
                    ekle.Parameters.AddWithValue("$ek", $" | yeniden kuyruga alindi: {yeniNo}");
                    ekle.Parameters.AddWithValue("$olz", simdi.ToString("O"));
                    ekle.ExecuteNonQuery();
                }
                tx.Commit();

                alinan++;
                _depo.OlayYaz("KUYRUK_ASKIDA_YENIDEN", $"{a.Tur} {a.Plaka} {a.IslemNo} -> {yeniNo} EntryId={sunucuEntryId.Value}");
            }
            catch (Exception ex)
            {
                _olayLogu?.Invoke("ASKIDA_YENIDEN_HATA", $"{a.IslemNo}: {ex.Message}");
            }
        }
        return alinan;
    }

    /// <summary>ASKIDA geri cekilme suresi: 5 dk * 2^(n-1), en cok 6 saat.</summary>
    private static TimeSpan AskidaBekleme(int deneme)
    {
        var dk = 5.0 * Math.Pow(2, Math.Max(0, deneme - 1));
        return TimeSpan.FromMinutes(Math.Min(dk, 360));
    }

    /// <summary>Açılışta çağrılır: GONDERILIYOR gibi ara durumda kalmış satır YOK (K6) — bu tasarımda
    /// zaten yalnız BEKLIYOR/TAMAM/RED durumları kullanıldığı için ek işlem gerekmez, yine de
    /// bütünlük için burada bırakıldı.</summary>
    public void AcilistaKurtar()
    {
        using var con = _depo.YeniBaglanti();
        using var cmd = con.CreateCommand();
        cmd.CommandText = "UPDATE islem_kuyrugu SET durum='BEKLIYOR' WHERE durum='GONDERILIYOR'";
        cmd.ExecuteNonQuery();
    }
}
