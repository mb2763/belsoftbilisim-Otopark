using System.Net.Http.Json;
using System.Text.Json;

namespace Otopark.Api.Services;

public partial class VehicleParkApiService
{
    private readonly HttpClient _http;

    public VehicleParkApiService(HttpClient http)
    {
        _http = http;
    }

    public async Task<VehicleParkEntryResponse?> AddEntryAsync(VehicleParkEntryRequest req)
    {
        var url = "VehiclePark/AddVehicleParkEntry";

        using var response = await _http.PostAsJsonAsync(url, req, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        var json = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            // 400 vb. hatalarda API'nin dondurdugu hata mesajini parse etmeye calis
            try
            {
                var errorResult = JsonSerializer.Deserialize<VehicleParkEntryResponse>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
                if (errorResult != null) return errorResult;
            }
            catch { }

            // Parse edilemezse genel hata don
            return new VehicleParkEntryResponse
            {
                Errors = new List<ErrorMessageObject>
                {
                    new() { Message = $"{(int)response.StatusCode} - {json}" }
                }
            };
        }

        return JsonSerializer.Deserialize<VehicleParkEntryResponse>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }

    public async Task<string?> GetEntryImageBase64Async(long entryId)
    {
        using var response = await _http.PostAsJsonAsync("GetImage", entryId);
        if (!response.IsSuccessStatusCode) return null;
        var base64 = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(base64) || base64 == "null") return null;
        return base64.Trim('"');
    }

    public async Task<AddVehicleCreditResponse?> AddVehicleCreditAsync(AddVehicleCreditRequest req)
    {
        using var response = await _http.PostAsJsonAsync("VehicleParkCredit/AddVehicleCredit", req,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<AddVehicleCreditResponse>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    /// <summary>
    /// Borcu siler (sunucu: IS_DELETE = 1, arac CREDIT'i yeniden hesaplanir).
    /// Basari = HTTP 2xx ve hata listesi bos. Sunucu mesai disinda reddedebilir;
    /// o durumda hata metni doner, cagiran eski akisa devam eder.
    /// </summary>
    public async Task<(bool basarili, string? hata)> DeleteVehicleCreditAsync(long id, long currentUserId)
    {
        try
        {
            using var response = await _http.PostAsync(
                $"VehicleParkCredit/DeleteVehicleCredit?id={id}&currentUserId={currentUserId}", null);
            var json = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) return (false, $"HTTP {(int)response.StatusCode}");

            // Sunucu ModelResult doner; ad bicimi (errors / Errors) sunucu ayarina bagli.
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (true, null);
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (!p.Name.Equals("errors", StringComparison.OrdinalIgnoreCase)) continue;
                if (p.Value.ValueKind != JsonValueKind.Array || p.Value.GetArrayLength() == 0) break;

                string? mesaj = null;
                var ilk = p.Value[0];
                if (ilk.ValueKind == JsonValueKind.Object)
                    foreach (var q in ilk.EnumerateObject())
                        if (q.Name.Equals("message", StringComparison.OrdinalIgnoreCase))
                            mesaj = q.Value.ToString();
                return (false, mesaj ?? "sunucu hatasi");
            }
            return (true, null);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }

    public async Task<double> GetParkPriceAsync(long entryId)
    {
        var url = "VehiclePark/GetParkPrice";

        using var response = await _http.PostAsJsonAsync(url, new { entryId = entryId });

        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) return 0;

        if (double.TryParse(json, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var price))
            return price;
        return 0;
    }

    public async Task<VehicleParkExitResponse?> AddExitAsync(VehicleParkExitRequest req)
    {
        var url = "VehiclePark/AddVehicleExit";

        using var response = await _http.PostAsJsonAsync(url, req, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        var json = await response.Content.ReadAsStringAsync();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        if (!response.IsSuccessStatusCode)
        {
            try
            {
                var errorResult = JsonSerializer.Deserialize<VehicleParkExitResponse>(json, options);
                if (errorResult != null) return errorResult;
            }
            catch { }

            return new VehicleParkExitResponse
            {
                Errors = new List<ErrorMessageObject>
                {
                    new() { Message = $"{(int)response.StatusCode} - {json}" }
                }
            };
        }

        return JsonSerializer.Deserialize<VehicleParkExitResponse>(json, options);
    }

    /// <summary>
    /// Mevcut bir arac giris kaydinin plakasini gunceller.
    /// Yeni plaka backend'de kayitli olmalidir; degilse Errors dolu doner.
    /// </summary>
    public async Task<UpdatePlateResponse?> UpdateEntryPlateAsync(long entryId, string newPlate, long companyId, long currentUserId)
    {
        var url = "VehiclePark/UpdateVehicleParkEntryPlate";

        using var response = await _http.PostAsJsonAsync(url, new
        {
            entryId = entryId,
            newPlate = newPlate,
            companyId = companyId,
            currentUserId = currentUserId
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        var json = await response.Content.ReadAsStringAsync();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        if (!response.IsSuccessStatusCode)
        {
            try
            {
                var errorResult = JsonSerializer.Deserialize<UpdatePlateResponse>(json, options);
                if (errorResult != null) return errorResult;
            }
            catch { }

            return new UpdatePlateResponse
            {
                Errors = new List<ErrorMessageObject>
                {
                    new() { Message = $"{(int)response.StatusCode} - {json}" }
                }
            };
        }

        return JsonSerializer.Deserialize<UpdatePlateResponse>(json, options);
    }
}

public class UpdatePlateResponse
{
    public List<ErrorMessageObject>? Errors { get; set; }
    public object? Result { get; set; }
}

// ===== EK API'LER =====

public partial class VehicleParkApiService
{
    /// <summary>
    /// Bir arac giris kaydini siler (iptal). Backend yumusak silme yapar (IsDelete=true).
    /// </summary>
    /// <summary>
    /// TAM IPTAL — web Plaka Revizyon ekraniyla AYNI ucu kullanir.
    /// Cikisi yoksa: giris + giris borcu (VEHICLE_EXIT_ID=0) iptal edilir.
    /// Cikisi varsa: giris + cikis + cikisa bagli borclar iptal edilir.
    /// Her iki durumda VEHICLE_DEFINITION.CREDIT iptal edilen borc kadar azalir,
    /// ACIKLAMA alanlarina "IPTAL - neden" yazilir, revizyon logu dusulur.
    /// </summary>
    /// <summary>
    /// Girise (ve varsa cikislarina) ACIKLAMA notu yazar.
    /// "Borclu Cikisi Yap" aksiyonunu kayit altina almak icin kullanilir.
    /// Not yazilamazsa islem bozulmaz; cagiran taraf sonucu bilgi amacli kullanir.
    /// </summary>
    public async Task<bool> AddEntryNoteAsync(long entryId, long companyId, string note)
    {
        try
        {
            var url = $"VehiclePark/AddEntryNote?id={entryId}&companyId={companyId}"
                    + $"&note={Uri.EscapeDataString(note ?? "")}";
            using var response = await _http.PostAsync(url, null);
            return response.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>
    /// MISAFIR ARAC ISARETI (24.08.2026).
    /// Sunucuda VEHICLE_PLATE_REVISION'a "MISAFIR" logu dusulur ve aciklama yazilir.
    /// UCRET/CIKIS akisina etkisi YOKTUR; yalnizca isaret ve rapor icindir.
    /// Sunucu eski surumse (uc yoksa) false doner, cagiran taraf kullaniciyi uyarir.
    /// </summary>
    public async Task<bool> MarkGuestVehicleAsync(long entryId, long companyId, long currentUserId, string note)
    {
        try
        {
            var url = $"VehiclePark/MarkGuestVehicle?id={entryId}&companyId={companyId}"
                    + $"&currentUserId={currentUserId}&note={Uri.EscapeDataString(note ?? "")}";
            using var response = await _http.PostAsync(url, null);
            if (!response.IsSuccessStatusCode) return false;

            // Sunucu ModelResult doner; hata listesi doluysa islem BASARISIZDIR.
            var json = await response.Content.ReadAsStringAsync();
            if (!string.IsNullOrWhiteSpace(json) &&
                json.IndexOf("\"message\"", StringComparison.OrdinalIgnoreCase) >= 0 &&
                json.IndexOf("\"errors\":[]", StringComparison.OrdinalIgnoreCase) < 0 &&
                json.IndexOf("\"errors\":null", StringComparison.OrdinalIgnoreCase) < 0)
            {
                // Hata dizisi bos degil -> basarisiz
                return false;
            }
            return true;
        }
        catch { return false; }
    }

    public async Task<DeleteEntryResponse?> CancelEntryAsync(long entryId, long companyId, long currentUserId, string reason)
    {
        var url = $"VehiclePark/CancelVehicleParkEntry?id={entryId}&companyId={companyId}"
                + $"&currentUserId={currentUserId}&reason={Uri.EscapeDataString(reason ?? "")}";
        using var response = await _http.PostAsync(url, null);
        var json = await response.Content.ReadAsStringAsync();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        if (!response.IsSuccessStatusCode)
        {
            try
            {
                var err = JsonSerializer.Deserialize<DeleteEntryResponse>(json, options);
                if (err != null) return err;
            }
            catch { }

            return new DeleteEntryResponse
            {
                Errors = new List<ErrorMessageObject>
                {
                    new() { Message = $"{(int)response.StatusCode} - {json}" }
                }
            };
        }
        return JsonSerializer.Deserialize<DeleteEntryResponse>(json, options);
    }

    public async Task<DeleteEntryResponse?> DeleteEntryAsync(long entryId, long companyId, long currentUserId)
    {
        var url = $"VehiclePark/DeleteVehicleParkEntry?id={entryId}&companyId={companyId}&currentUserId={currentUserId}";
        using var response = await _http.PostAsync(url, null);
        var json = await response.Content.ReadAsStringAsync();
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        if (!response.IsSuccessStatusCode)
        {
            try
            {
                var err = JsonSerializer.Deserialize<DeleteEntryResponse>(json, options);
                if (err != null) return err;
            }
            catch { }

            return new DeleteEntryResponse
            {
                Errors = new List<ErrorMessageObject>
                {
                    new() { Message = $"{(int)response.StatusCode} - {json}" }
                }
            };
        }
        return JsonSerializer.Deserialize<DeleteEntryResponse>(json, options);
    }

    /// <summary>
    /// Aracin tum bolgelerdeki kredi kayitlarini doner (borc + odeme detaylari).
    ///
    /// HATA DURUMUNDA ISTISNA FIRLATIR — BOS LISTE DONMEZ (18.08.2026).
    ///
    /// Onceden burada "if (!response.IsSuccessStatusCode) return new();" vardi.
    /// Sunucu 500 dondugunde ya da uc erisilemedigi'nde cagiran taraf BOS LISTE
    /// aliyor, bunu "borcu yok" diye yorumluyor ve BORCLU ARACIN BARIYERINI
    /// ACIYORDU. Sessiz basarisizlik yerine artik istisna firlatiliyor; cikis
    /// akisi bunu yakalayip cikisi DURDURUR (bkz. GetVehicleDebtsAsync).
    /// </summary>
    /// <summary>
    /// KAPALI OTOPARK CIKISI (27.08.2026) - ortak AddExitAsync'ten AYRI uc.
    ///
    /// NEDEN AYRI: kapali otoparkta para BARIYERDE DEGIL KIOSKTA alinir; cikis
    /// yalnizca kayit tutar. Ortak uc "bu cikista para aliniyor" varsayimiyla
    /// PARK_PAYMENTS satiri acar, PAYTR faturasi keser ve odeme tipi HGS ise
    /// gercek provizyon dener - ucu de kapali otoparkta MUKERRER olurdu.
    ///
    /// Sunucuda uc yoksa (eski surum) EndpointMissing doner; cagiran taraf eski uca
    /// duser ve cikis calismaya devam eder.
    /// (14.12.2026) Ag hatasi / zaman asimi artik EndpointMissing DEGIL, AgHatasi doner
    /// (bkz. asagidaki catch); cagiran cikisi yerel kuyruga yazar.
    /// </summary>
    public async Task<ClosedParkExitCall> AddClosedParkExitAsync(ClosedParkExitRequest req)
    {
        try
        {
            // JSON SOZLESMESI ACIK YAZILIR (ortuk varsayilana guvenilmez).
            // Sunucu services.AddControllers() ile calisiyor, yani yanit CAMELCASE
            // ("success", "calculatedFee"). Istekte de ayni politika kullanilir.
            // AddExitAsync ile birebir ayni kalip - bu dosyanin yerlesik deseni.
            using var response = await _http.PostAsJsonAsync(
                "VehiclePark/AddClosedParkExit", req,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            // YALNIZCA "UC YOK" DURUMUNDA ESKI YOLA DUSULUR.
            // 404 = yol tanimsiz (sunucu henuz guncellenmemis), 405 = yontem yok.
            // Diger her basarisizlikta (500, 502, zaman asimi) cikis satiri
            // YAZILMIS OLABILIR; eski uca dusmek MUKERRER CIKIS uretirdi.
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound ||
                response.StatusCode == System.Net.HttpStatusCode.MethodNotAllowed)
            {
                return new ClosedParkExitCall { EndpointMissing = true };
            }

            if (!response.IsSuccessStatusCode)
                return new ClosedParkExitCall();   // istek basarisiz - eski uca DUSULMEZ

            var json = await response.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(json))
                return new ClosedParkExitCall();

            var sonuc = JsonSerializer.Deserialize<ClosedParkExitResultDto>(
                json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            return new ClosedParkExitCall { Result = sonuc };
        }
        catch (HttpRequestException hex) when (
            hex.StatusCode == System.Net.HttpStatusCode.NotFound ||
            hex.StatusCode == System.Net.HttpStatusCode.MethodNotAllowed)
        {
            return new ClosedParkExitCall { EndpointMissing = true };
        }
        catch
        {
            // (14.12.2026) AG HATASI / ZAMAN ASIMI / COZUMLENEMEYEN YANIT.
            // Onceden burada EndpointMissing donuluyordu ("istek gitmedi, eski uca dusmek
            // guvenli"). Iki sorunu vardi:
            //   - zaman asiminda istek sunucuya GITMIS ve cikis YAZILMIS olabilir; eski uca
            //     dusmek mukerrer cikis + PARK_PAYMENTS uretirdi,
            //   - eski uc da ayni hatayi alip istisna firlatiyor, bariyer ZATEN ACILMIS
            //     aracin cikis kaydi hicbir yere yazilmadan kayboluyordu.
            // Artik eski uca DUSULMEZ; cagiran cikisi KAPALI_CIKIS olarak yerel kuyruga yazar
            // (sunucu cikis zaten varsa "AlreadyExited" ile TAMAM der, mukerrer olmaz).
            return new ClosedParkExitCall { AgHatasi = true };
        }
    }

    public async Task<List<VehicleCreditDto>> GetVehicleCreditsAsync(long vehicleDefinitionId)
    {
        var url = $"VehicleParkCredit/GetVehicleCredits?vehicleDefinitionId={vehicleDefinitionId}";
        using var response = await _http.PostAsync(url, null);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Borc sorgusu basarisiz (HTTP {(int)response.StatusCode}).");

        var json = await response.Content.ReadAsStringAsync();
        var liste = JsonSerializer.Deserialize<List<VehicleCreditDto>>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (liste == null)
            throw new HttpRequestException("Borc sorgusu cozumlenemedi (bos/bozuk yanit).");

        return liste;
    }

    /// <summary>
    /// Plakanin AKTIF aboneligi var mi kontrol eder.
    /// Kapali Otopark Desktop arac girisinde A (yesil) / N (sari) badge icin.
    /// </summary>
    /// <param name="zoneId">
    /// Giris bolgesi. Bolge KAPALI OTOPARK (ZoneClassId=424) ise sunucu, aracin aboneliginin de
    /// kapali otoparka ait olmasini sart kosar; yol kenari aboneligi "abone" sayilmaz.
    /// 0 gonderilirse bolge kontrolu uygulanmaz (eski davranis).
    /// </param>
    public async Task<SubscriptionCheckResponse> CheckSubscriptionAsync(string plate, long companyId, long zoneId = 0)
    {
        try
        {
            var url = $"VehiclePark/CheckSubscription?plate={Uri.EscapeDataString(plate)}&companyId={companyId}&zoneId={zoneId}";
            using var response = await _http.GetAsync(url);
            if (!response.IsSuccessStatusCode)
                return new SubscriptionCheckResponse { IsSubscriber = false };
            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SubscriptionCheckResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return result ?? new SubscriptionCheckResponse { IsSubscriber = false };
        }
        catch
        {
            return new SubscriptionCheckResponse { IsSubscriber = false };
        }
    }

    // ===== YIKAMA (Wash) =====

    /// <summary>
    /// Kapali otoparktaki son N icerideki arac (yikama listesi).
    /// ONCE Wash/GetRecentEntries denenir (ucret + "fisli mi" bilgisi oradan gelir).
    /// O uc nokta hata verir ya da BOS donerse (ornegin sunucuda eski surum varsa),
    /// dashboard'in da kullandigi CALISAN uc noktalardan (Zone/GetZones +
    /// VehiclePark/GetVehicleParkByZoneToday) liste kurulur. Boylece yikama ekrani
    /// API guncellenmemis olsa bile plakalari gosterir.
    /// </summary>
    /// <param name="minutes">
    /// 0'dan buyukse yalnizca son N dakika icinde giris yapmis araclar. API guncel
    /// degilse bu parametre yok sayilir; cagiran taraf ayrica KENDI de suzer.
    /// </param>
    public async Task<List<WashEntryDto>> GetWashRecentEntriesAsync(long companyId, int take = 15, int minutes = 0)
    {
        // 1) Asil uc nokta
        try
        {
            var url = $"Wash/GetRecentEntries?companyId={companyId}&take={take}"
                      + (minutes > 0 ? $"&minutes={minutes}" : "");
            using var response = await _http.GetAsync(url);
            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadAsStringAsync();
                var env = JsonSerializer.Deserialize<WashEntriesEnvelope>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (env?.Data != null && env.Data.Count > 0)
                    return env.Data;
            }
        }
        catch { /* yedek yola dusulur */ }

        // 2) YEDEK: kapali otopark bolgeleri -> bugun iceride olan araclar
        try { return await GetWashEntriesFallbackAsync(companyId, take); }
        catch { return new(); }
    }

    /// <summary>Yedek yol: Zone/GetZones (424) + VehiclePark/GetVehicleParkByZoneToday.</summary>
    private async Task<List<WashEntryDto>> GetWashEntriesFallbackAsync(long companyId, int take)
    {
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        // Serbest sure (bu uc nokta calisiyor)
        int freeMinutes = 120;
        try
        {
            using var fr = await _http.GetAsync($"Wash/GetFreeMinutes?companyId={companyId}");
            if (fr.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await fr.Content.ReadAsStringAsync());
                if (doc.RootElement.TryGetProperty("freeMinutes", out var fm) && fm.TryGetInt32(out var v) && v > 0)
                    freeMinutes = v;
            }
        }
        catch { }

        // Kapali otopark (424) bolgeleri
        var zoneIds = new List<long>();
        try
        {
            using var zr = await _http.PostAsJsonAsync("Zone/GetZones",
                new { IsActive = true, CompanyId = companyId, ZoneClassId = 424 });
            if (zr.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await zr.Content.ReadAsStringAsync());
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    foreach (var z in doc.RootElement.EnumerateArray())
                        if (z.TryGetProperty("id", out var idEl) && idEl.TryGetInt64(out var zid))
                            zoneIds.Add(zid);
            }
        }
        catch { }
        if (zoneIds.Count == 0) return new();

        var now = DateTime.Now;
        var list = new List<WashEntryDto>();

        foreach (var zid in zoneIds)
        {
            try
            {
                using var pr = await _http.PostAsJsonAsync("VehiclePark/GetVehicleParkByZoneToday",
                    new { CompanyId = companyId, EntryZoneId = zid });
                if (!pr.IsSuccessStatusCode) continue;

                using var doc = JsonDocument.Parse(await pr.Content.ReadAsStringAsync());
                if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;

                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    // Cikisi yapilmis araclar yikama listesine girmez
                    if (e.TryGetProperty("exitId", out var ex) && ex.ValueKind != JsonValueKind.Null) continue;

                    string plate = e.TryGetProperty("plate", out var p) ? (p.GetString() ?? "") : "";
                    if (string.IsNullOrWhiteSpace(plate)) continue;

                    long entryId = e.TryGetProperty("entryId", out var ei) && ei.TryGetInt64(out var eid) ? eid : 0;
                    DateTime entryTime = e.TryGetProperty("entryTimestamp", out var et) && et.TryGetDateTime(out var dt) ? dt : now;
                    decimal fee = 0m;
                    if (e.TryGetProperty("calculatedFee", out var cf) && cf.ValueKind == JsonValueKind.Number)
                        fee = cf.GetDecimal();

                    int minutesIn = (int)(now - entryTime).TotalMinutes;
                    int remaining = freeMinutes - minutesIn;

                    list.Add(new WashEntryDto
                    {
                        EntryId = entryId,
                        Plate = plate,
                        EntryTime = entryTime,
                        MinutesIn = minutesIn,
                        ZoneId = zid,
                        AlreadyWashed = false,          // fis bilgisi yalnizca Wash uc noktasinda var
                        FreeMinutes = freeMinutes,
                        RemainingMinutes = remaining > 0 ? remaining : 0,
                        IsExpired = remaining <= 0,
                        Fee = remaining <= 0 ? fee : 0m
                    });
                }
            }
            catch { /* bu bolge atlanir */ }
        }

        return list
            .GroupBy(x => x.EntryId)
            .Select(g => g.First())
            .OrderByDescending(x => x.EntryTime)
            .Take(take)
            .ToList();
    }

    /// <summary>
    /// CIKIS ANINDA cagrilir: bu girise ait aktif yikama fisi var mi, ucretsiz sure dolmus mu?
    /// hasWashReceipt=true + isExpired=false ise otopark ucreti/borcu yikama ile karsilanmis
    /// sayilir (cikis engellenmez). Hata/eris ilememe durumunda GUVENLI TARAF: hasWashReceipt=false
    /// doner (yani yikama yoktu gibi davranilir, normal borc kontrolu calisir).
    /// </summary>
    public async Task<WashStatusResult> GetWashStatusAsync(long companyId, long vehicleEntryId)
    {
        try
        {
            var url = $"Wash/GetWashStatus?companyId={companyId}&vehicleEntryId={vehicleEntryId}";
            using var response = await _http.GetAsync(url);
            if (!response.IsSuccessStatusCode) return new WashStatusResult();
            var json = await response.Content.ReadAsStringAsync();
            var res = JsonSerializer.Deserialize<WashStatusResult>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return res ?? new WashStatusResult();
        }
        catch
        {
            return new WashStatusResult();
        }
    }

    /// <summary>Yikama fisi bas. Basariliysa Success=true ve tutar/sure bilgileri doner.</summary>
    public async Task<WashReceiptResult> PrintWashReceiptAsync(long companyId, long currentUserId, long vehicleEntryId, int freeMinutes)
    {
        try
        {
            var body = new
            {
                CompanyId = companyId,
                CurrentUserId = currentUserId,
                VehicleEntryId = vehicleEntryId,
                FreeMinutes = freeMinutes
            };
            using var response = await _http.PostAsJsonAsync("Wash/PrintReceipt", body);
            var json = await response.Content.ReadAsStringAsync();
            var res = JsonSerializer.Deserialize<WashReceiptResult>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (res == null) return new WashReceiptResult { Code = 0, Message = "Bos yanit" };
            return res;
        }
        catch (Exception ex)
        {
            return new WashReceiptResult { Code = 0, Message = ex.Message };
        }
    }
}

/// <summary>Wash/GetWashStatus yaniti. Code!=1 ya da network hatasi olursa varsayilan (guvenli) degerler kalir.</summary>
public class WashStatusResult
{
    public int Code { get; set; }
    public bool HasWashReceipt { get; set; }
    public bool IsExpired { get; set; }
    public int RemainingMinutes { get; set; }
    public decimal Fee { get; set; }
}

public class SubscriptionCheckResponse
{
    public bool IsSubscriber { get; set; }
    public string? SubscriptionName { get; set; }
    public DateTime? FinishDate { get; set; }
}

public class WashEntriesEnvelope
{
    public int Code { get; set; }
    public string? Message { get; set; }
    public List<WashEntryDto>? Data { get; set; }
}

public class WashEntryDto
{
    public long EntryId { get; set; }
    public string? Plate { get; set; }
    public DateTime EntryTime { get; set; }
    public int MinutesIn { get; set; }
    public long ZoneId { get; set; }
    public bool AlreadyWashed { get; set; }
    /// <summary>Aracin bu otoparkta gecerli aboneligi var mi? (Eski sunucu gondermez: false.)</summary>
    public bool IsSubscriber { get; set; }

    /// <summary>Tanimli ucretsiz (serbest) sure — dakika. WASH_SETTING'ten gelir.</summary>
    public int FreeMinutes { get; set; }
    /// <summary>Ucretsiz sureden geriye kalan dakika (0 = doldu).</summary>
    public int RemainingMinutes { get; set; }
    /// <summary>Ucretsiz sure doldu mu?</summary>
    public bool IsExpired { get; set; }
    /// <summary>Sure dolduysa ilgili otoparkin ucreti.</summary>
    public decimal Fee { get; set; }
}

public class WashReceiptResult
{
    public int Code { get; set; }                 // 1=basarili, 0=hata
    public string? Message { get; set; }
    public long ReceiptId { get; set; }
    public string? Plate { get; set; }
    public DateTime? EntryTime { get; set; }
    public DateTime? ReceiptTime { get; set; }
    public int MinutesIn { get; set; }
    public int FreeMinutes { get; set; }
    public decimal ChargedAmount { get; set; }
    public bool IsFree { get; set; }
    public bool Success => Code == 1;
}

public class DeleteEntryResponse
{
    public List<ErrorMessageObject>? Errors { get; set; }
    public object? Result { get; set; }
}

/// <summary>KAPALI OTOPARK CIKIS ISTEGI (27.08.2026) - sunucudaki ClosedParkExitModel ile birebir.</summary>
public class ClosedParkExitRequest
{
    public long CompanyId { get; set; }
    public long VehicleEntryId { get; set; }
    public long ExitZoneId { get; set; }
    public long ExitUserId { get; set; }
    public long CurrentUserId { get; set; }
    public DateTime? ExitTimeStamp { get; set; }
    public string? Photo { get; set; }

    /// <summary>
    /// POLITIKA GEREGI UCRETSIZ CIKIS (yikama fisi, abone vb.).
    /// Borc ACIK olsa bile cikis "odenmedi" sayilmaz; EXIT_CODE bugune kadarki
    /// gibi 1 yazilir ve mevcut raporlarin sayilari degismez.
    /// </summary>
    public bool UcretsizCikis { get; set; }
}

/// <summary>KAPALI OTOPARK CIKIS SONUCU. Bariyer YALNIZCA Success = true iken acilir.</summary>
public class ClosedParkExitResultDto
{
    public bool Success { get; set; }
    public long ExitId { get; set; }
    public decimal CalculatedFee { get; set; }
    public short ExitCode { get; set; }

    /// <summary>"ODENDI" | "ABONE" | "MISAFIR" | "UCRETSIZ" | "BORCLU" | "ZATEN_CIKMIS"</summary>
    public string? Reason { get; set; }

    /// <summary>
    /// Cikis kaydi ZATEN VAR. Success = false doner ama HATA DEGILDIR -
    /// bariyer ACILMALIDIR, aksi halde arac icerde kilitli kalir.
    /// </summary>
    public bool AlreadyExited { get; set; }

    public string? Message { get; set; }
}

/// <summary>
/// KAPALI OTOPARK CIKIS CAGRISININ SONUCU (27.08.2026).
///
/// NEDEN AYRI BIR SARMALAYICI: "sunucuda uc YOK" ile "istek BASARISIZ" birbirinden
/// AYRILMAK ZORUNDA. Ikisi de null donseydi, uc cikis satirini YAZIP yanit yolda
/// kaybolduğunda (zaman asimi, 502, baglanti kopmasi) istemci ESKI uca duser ve
/// AYNI GIRISE IKINCI bir VEHICLE_PARK_EXIT + PARK_PAYMENTS satiri acilirdi -
/// tam da bu tasarimin onlemek istedigi sey.
/// </summary>
public sealed class ClosedParkExitCall
{
    /// <summary>Uc sunucuda YOK (404/405). Yalnizca bu durumda ESKI uca dusulur.</summary>
    public bool EndpointMissing { get; set; }

    /// <summary>
    /// (14.12.2026) Sunucuya ulasilamadi / zaman asimi / yanit cozumlenemedi. Result null'dur;
    /// cikis yazilmis OLABILIR. Eski uca dusulmez, cagiran cikisi yerel kuyruga yazar.
    /// </summary>
    public bool AgHatasi { get; set; }

    /// <summary>
    /// Sunucudan gelen sonuc. EndpointMissing = false iken null ise istek
    /// BASARISIZ olmustur; cikis yazilmis OLABILIR, bu yuzden ESKI uca
    /// DUSULMEZ ve bariyer ACILMAZ.
    /// </summary>
    public ClosedParkExitResultDto? Result { get; set; }
}

public class VehicleCreditDto
{
    public long Id { get; set; }
    public long VehicleDefinitionId { get; set; }
    public long? ZoneId { get; set; }
    public string? ZoneName { get; set; }
    public long? VehicleExitId { get; set; }

    /// <summary>
    /// Borcun ait oldugu GIRIS kaydi. Bu girise ait borc ile ESKI ziyaretlerden
    /// kalan borcu ayirt etmek icin gerekli (bkz. cikis akisi).
    /// Eski kayitlarda NULL olabilir.
    /// </summary>
    public long? VehicleEntryId { get; set; }

    public decimal DebtAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal Balance { get; set; }
    public string? Description { get; set; }
    public DateTime CreateDate { get; set; }
}
