using Frunner.Core.Intent;

namespace Frunner.IntentLab;

/// <summary>
/// Sentetik Türkçe eğitim verisi: etiket başına şablonlar ve doldurucu sözcük listeleri. Şablonlar ve doldurucular eğitim / doğrulama /
/// sınama olarak AYRI bölünür; yani sınama kümesindeki cümle kalıpları ve sözcükler eğitimde hiç görülmemiştir. Bu yine de gerçek
/// kullanıcıdan uzaktır: asıl ölçü elle yazılmış data/gold.tsv'dir.
/// </summary>
static class Generator
{
    public const string File = "file", Mail = "mail", Rate = "rate", Calc = "calc", App = "app", Web = "web", Chat = "chat";

    static readonly Dictionary<string, string[]> Slots = new()
    {
        ["doc"] = ["sözleşme", "teklif", "fatura", "bütçe", "rapor", "sunum", "tutanak", "şartname", "irsaliye", "sipariş formu", "toplantı notu", "fiyat listesi", "ihale dosyası", "tedarikçi listesi", "stok raporu", "proforma", "kontrat", "özgeçmiş", "gider tablosu", "satış raporu", "plan", "taslak", "ekstre", "makbuz", "analiz"],
        ["kisi"] = ["Ahmet", "Mehmet", "Ayşe", "Fatma", "Ali", "Zeynep", "Mustafa", "Elif", "Hasan", "Emre", "Selin", "Can", "Deniz", "Burak", "Merve", "Okan", "Gizem", "Kemal", "Leyla", "Orhan", "Pınar", "Tolga", "Sevgi", "Murat", "Ebru"],
        ["ext"] = ["docx", "pdf", "xlsx", "pptx", "txt", "jpg", "png", "zip", "csv", "mp4", "doc", "xls", "rar", "ppt", "dwg"],
        ["folder"] = ["masaüstü", "belgeler", "indirilenler", "resimler", "d sürücüsü", "proje klasörü", "arşiv", "müşteriler klasörü", "ortak klasör", "yedekler"],
        ["mailnoun"] = ["fatura", "teklif", "sipariş", "toplantı daveti", "ödeme hatırlatması", "onay", "şikayet", "fiyat talebi", "sevkiyat bilgisi", "sözleşme taslağı", "davet", "rapor", "cevap", "bildirim", "hatırlatma"],
        ["konu"] = ["proje", "ihale", "ödeme", "sevkiyat", "bütçe", "toplantı", "teslimat", "fiyat teklifi", "stok", "kargo", "iade", "sözleşme yenileme", "yıllık izin", "eğitim", "denetim"],
        ["time"] = ["geçen hafta", "bugün", "dün", "bu ay", "geçen ay", "bu hafta", "son 3 gün", "mart ayı", "ocak ayı", "geçen yıl"],
        ["amount"] = ["100", "2.500", "1.250,50", "75,5", "12", "350", "5000", "47", "999", "20", "1.000.000", "8,25", "640", "15", "3.200"],
        ["cur"] = ["dolar", "euro", "sterlin", "usd", "eur", "gbp", "isviçre frankı", "yen", "ruble", "riyal", "dinar", "kanada doları", "avustralya doları", "isveç kronu", "çin yuanı"],
        ["app"] = ["chrome", "excel", "word", "outlook", "hesap makinesi", "not defteri", "ayarlar", "görev yöneticisi", "paint", "terminal", "spotify", "vs code", "teams", "zoom", "powershell", "edge", "firefox", "whatsapp", "slack", "docker", "photoshop", "vlc", "steam", "discord", "denetim masası"],
        ["city"] = ["istanbul", "ankara", "izmir", "bursa", "antalya", "adana", "konya", "trabzon", "eskişehir", "gaziantep", "samsun", "mersin"],
        ["team"] = ["galatasaray", "fenerbahçe", "beşiktaş", "trabzonspor", "başakşehir", "real madrid", "barcelona", "liverpool", "milan", "inter"],
        ["brand"] = ["iphone 15", "samsung s24", "ps5", "tesla model y", "airpods", "macbook air", "rtx 4060", "kindle", "xiaomi 14", "dyson süpürge", "apple watch", "nintendo switch"],
        ["thing"] = ["kuantum bilgisayar", "enflasyon", "blockchain", "ozon tabakası", "fotosentez", "kdv", "stopaj", "mantar zehirlenmesi", "bitcoin", "yapay zeka", "demokrasi", "vergi levhası", "borsa", "ssl sertifikası", "dns"],
        ["food"] = ["mantı", "menemen", "baklava", "pilav", "karnıyarık", "mercimek çorbası", "lahmacun", "kek", "börek", "sütlaç"],
        ["place"] = ["eczane", "benzinlik", "market", "hastane", "restoran", "atm", "kuaför", "otopark", "kırtasiye", "cafe"],
        ["text"] = ["şiir", "e-posta", "dilekçe", "özgeçmiş", "kapak yazısı", "tebrik mesajı", "hikaye", "slogan", "özür mektubu", "teşekkür notu", "konuşma metni", "reklam metni"],
        ["lang"] = ["ingilizceye", "almancaya", "fransızcaya", "türkçeye", "ispanyolcaya", "rusçaya", "arapçaya", "italyancaya"],
        ["subject"] = ["yapay zeka", "iklim değişikliği", "yeni ürün", "toplantı", "satınalma süreci", "tedarik zinciri", "verimlilik", "uzaktan çalışma", "dijital dönüşüm", "stres yönetimi"],
        ["n"] = ["2", "3", "5", "7", "10", "12", "15", "20", "25", "36", "48", "50", "64", "100", "125", "144", "250", "360", "1000"],
        ["op"] = ["+", "-", "*", "/"],
        ["opw"] = ["artı", "eksi", "çarpı", "bölü", "kere"],
        ["pct"] = ["5", "10", "18", "20", "8", "1", "25", "50"],
    };

    // şablonlar: {slot} doldurulur. Her satır ayrı bir şablon; konumuna göre eğitim/doğrulama/sınama bölünür.
    static readonly Dictionary<string, string[]> Templates = new()
    {
        [File] =
        [
            "{doc} {ext}", "{doc} dosyası", "{doc} dosyasını bul", "{doc} nerede", "{doc} {ext} dosyası", "{folder} klasöründeki {doc}",
            "{doc} {ext} indirilenlerde", "son açtığım {doc}", "{doc} excel", "{doc} word belgesi", "{kisi} için hazırladığım {doc} dosyası",
            "{folder} içindeki {ext} dosyaları", "{doc} pdf", "{doc} klasörü", "{doc} {time} kaydettiğim dosya", "{doc} sunumu pptx",
            "{kisi} {doc} {ext}", "{folder} klasöründe {doc} var mı", "{doc} taslağı", "{doc} {ext} dosyasını aç", "{doc} fotoğrafı {ext}",
            "{doc} {kisi} klasörü", "{ext} uzantılı {doc}", "{folder}ta {doc} dosyası", "eski {doc} dosyası", "{doc} belgesi", "{doc} {time} oluşturduğum dosya",
            "{doc} 2026 {ext}", "{doc} v2 {ext}", "{doc} final {ext}", "bilgisayarda {doc} dosyası ara", "{ext} {doc} listesi", "{doc} kopyası",
            "{kisi}'in gönderdiği {doc} dosyası", "{folder} {doc} {ext}",
        ],
        [Mail] =
        [
            "{kisi}'den gelen {mailnoun}", "{mailnoun} maili", "{kisi} mail attı mı", "{konu} konulu mail", "outlook'ta {konu}", "{kisi}'e gönderdiğim {mailnoun}",
            "{time} gelen {mailnoun} e-postası", "{konu} hakkında yazışma", "{kisi} ile yazışmalarım", "{mailnoun} e-postası", "okunmamış {mailnoun}",
            "{kisi} {mailnoun} gönderdi", "{mailnoun} için {kisi}'e cevap", "gelen kutusunda {konu}", "{kisi}'den {time} gelen mailler", "mail {konu}",
            "{konu} ile ilgili e-posta", "{kisi} cc'de olduğum {konu} maili", "{mailnoun} yazışması", "{time} aldığım {mailnoun} maili", "{kisi}'ye yazdığım {konu} maili",
            "outlook {mailnoun}", "{kisi} e-posta {konu}", "gönderilmiş {mailnoun} e-postaları", "{konu} maili kimden geldi", "{mailnoun} postası",
            "{kisi} ile {konu} yazışması", "{time} {kisi}'den e-posta", "ekli {mailnoun} olan mail", "{konu} konusunda gelen cevap", "{kisi} mailine cevap verdim mi",
            "mailimde {mailnoun} ara", "{konu} mailleri", "{kisi} adlı kişiden gelen {mailnoun}",
        ],
        [Rate] =
        [
            "{amount} {cur} kaç tl", "{cur} kuru", "bugün {cur} ne kadar", "{amount} {cur} kaç lira", "{cur} alış satış", "{cur} kaç tl", "{time} {cur} kuru",
            "{amount} {cur} tl", "{cur} ne kadar", "{cur} tl çevir", "{amount} {cur} kaç {cur}", "{cur} bugün kaç", "{cur} {cur} kuru", "{cur} satış fiyatı",
            "{amount} {cur} ne eder", "tcmb {cur} kuru", "{cur} alış kuru", "merkez bankası {cur}", "{amount} {cur} {cur} yap", "{cur}'ın değeri",
            "{time} {cur} kaçtı", "{cur} paritesi", "{cur} kuru ne durumda", "{amount} {cur} bozdursam kaç tl", "dövizde {cur}", "{cur} efektif satış",
            "{amount} {cur} tl karşılığı", "{cur} tl ne kadar oldu", "{cur} döviz kuru", "{amount} {cur} kaç para", "bugünkü {cur} kuru", "{cur} {time}",
            "{cur} kaç oldu", "{amount} {cur} cinsinden tl", "{cur} {cur} çevirici",
        ],
        [Calc] =
        [
            "{n} {op} {n}", "{n} {opw} {n}", "{n} yüzde {pct}", "{n}'nin %{pct}'si", "{n} {op} {n} {op} {n}", "karekök {n}", "{n} bölü {n}", "{n} {op} {n} {op} {n} {op} {n}",
            "({n} {op} {n}) {op} {n}", "{n} üzeri {pct}", "{n} kdv dahil", "%{pct} kdv {n}", "{n} {opw} {n} {opw} {n}", "{n}% {n}", "{n}*{n}",
            "{n}+{n}", "{n}/{n}", "{n}-{n}", "{n} çarpı {n} eksi {n}", "{n} sayısının yüzde {pct}'i", "{n} ile {n} toplamı", "{n} ile {n} farkı", "{n} kere {n}",
            "kdv hariç {n}", "{n} artı {n} bölü {n}", "{n} yüzde {pct} fazlası", "{n} yüzde {pct} eksiği", "{n} {op} ({n} {op} {n})", "{n}^{pct}", "{n} mod {n}",
            "ortalama {n} {n} {n}", "{n} {n} {n} toplamı", "{n} bölü {pct} kaç", "{n} {op} {n} = ", "hesapla {n} {op} {n}",
        ],
        [App] =
        [
            "{app}", "{app} aç", "{app} uygulaması", "{app} başlat", "{app}'i çalıştır", "{app}ı aç", "{app} programı", "{app} çalıştır", "aç {app}",
            "{app} penceresi", "{app} başlat lütfen", "{app} yi aç", "{app} uygulamasını başlat", "hızlıca {app}", "{app} programını aç", "{app} ü aç", "{app} uygulaması aç",
            "{app} start", "open {app}", "{app} getir", "{app} göster", "{app} lazım", "{app} açılsın", "{app} programına git", "{app} i başlat", "{app} yazılımı",
            "{app} aç bakalım", "bilgisayarda {app}", "{app} ekranı", "{app} gerek", "{app} ni çalıştır", "{app} lütfen", "şimdi {app}", "{app} uygulama", "{app} istiyorum",
        ],
        [Web] =
        [
            "{thing} nedir", "{city} hava durumu", "{team} maç sonucu", "{brand} fiyatı", "{thing} nasıl yapılır", "{thing} ne demek", "en yakın {place}",
            "{food} tarifi", "{city} nüfusu", "{brand} yorumları", "{team} puan durumu", "{city} {place} adresleri", "{thing} hakkında bilgi", "{brand} inceleme",
            "{city} yarın hava", "{food} nasıl yapılır", "{thing} neden olur", "{team} kadrosu", "{city} {place}", "{brand} özellikleri", "{brand} en ucuz",
            "{thing} tanımı", "{city} trafik durumu", "{team} fikstür", "{food} kaç kalori", "{thing} kimdir", "{city} nöbetçi {place}", "{brand} karşılaştırma",
            "{thing} anlamı", "{thing} wikipedia", "{city} otel fiyatları", "{brand} satın al", "{food} malzemeleri", "{thing} örnekleri", "{city} tarihi",
        ],
        [Chat] =
        [
            "bana bir {text} yaz", "{subject} hakkında {text} yaz", "bunu {lang} çevir", "{subject} konusunda fikir ver", "{subject} nedir açıkla",
            "{subject} için {text} hazırla", "şu metni özetle", "{subject} hakkında ne düşünüyorsun", "{text} yazar mısın", "{subject} üzerine kısa bir {text}",
            "{lang} çevirir misin", "bu cümleyi düzelt", "{subject} için öneri sun", "{text} taslağı hazırla {subject}", "{subject} ile ilgili {text} oluştur",
            "yardım eder misin {subject}", "bana {subject} anlat", "{subject} avantajları dezavantajları", "{text} yaz {subject}", "{subject} sence nasıl",
            "bu metni {lang} çevir", "{subject} için madde madde plan çıkar", "{subject} hakkında tavsiye ver", "kısa bir {text} lazım", "{text} önerisi ver",
            "{subject} nasıl anlatılır", "{subject} üzerine bir {text} yazabilir misin", "daha kibar yaz", "{subject} hakkında bir paragraf yaz", "özetle {subject}",
            "{text} yaz lütfen", "{subject} için örnek {text}", "bunu daha resmi yap", "{subject} konusunda yardımcı ol", "bana {subject} hakkında {text} yaz",
        ],
    };

    /// <summary>Şablon ve doldurucu bölme: eğitim %60, doğrulama %20, sınama %20 (her ikisi de ayrı).</summary>
    enum Split { Train, Dev, Test }

    static bool InSplit(int index, Split split) => split switch
    {
        Split.Train => index % 5 <= 2,
        Split.Dev => index % 5 == 3,
        _ => index % 5 == 4,
    };

    public static (List<IntentExample> Train, List<IntentExample> Dev, List<IntentExample> Test) Generate(int seed, int perLabelTrain = 700)
    {
        var rng = new Random(seed);
        return (Build(Split.Train, perLabelTrain, rng), Build(Split.Dev, perLabelTrain / 4, rng), Build(Split.Test, perLabelTrain / 4, rng));
    }

    static List<IntentExample> Build(Split split, int perLabel, Random rng)
    {
        var result = new List<IntentExample>();
        foreach (var (label, templates) in Templates)
        {
            var pool = templates.Where((_, i) => InSplit(i, split)).ToArray();
            for (int k = 0; k < perLabel; k++)
            {
                var template = pool[rng.Next(pool.Length)];
                result.Add(new IntentExample(Augment(Fill(template, split, rng), rng), label));
            }
        }
        return result;
    }

    static string Fill(string template, Split split, Random rng)
    {
        var sb = new System.Text.StringBuilder();
        int i = 0;
        while (i < template.Length)
        {
            if (template[i] != '{') { sb.Append(template[i++]); continue; }
            int end = template.IndexOf('}', i);
            var name = template[(i + 1)..end];
            var all = Slots[name];
            var values = all.Where((_, idx) => InSplit(idx, split)).ToArray();
            if (values.Length == 0) values = all; // kısa listede bölme boş kalırsa hepsi
            sb.Append(values[rng.Next(values.Length)]);
            i = end + 1;
        }
        return sb.ToString();
    }

    /// <summary>Gerçek kullanıcı yazımına yaklaştırır: küçük harf, bazen Türkçe karaktersiz, bazen bir yazım hatası.</summary>
    static string Augment(string text, Random rng)
    {
        text = text.ToLowerInvariant();
        if (rng.NextDouble() < 0.12 && text.Length > 5)
        {
            int p = rng.Next(1, text.Length - 1);
            text = rng.Next(3) switch
            {
                0 => text.Remove(p, 1),                                   // harf düşmesi
                1 => text[..p] + text[p + 1] + text[p] + text[(p + 2)..], // iki harf yer değiştirmesi
                _ => text.Insert(p, text[p].ToString()),                  // harf tekrarı
            };
        }
        return text;
    }
}
