# Frunner Outlook denemesi

Klasik Outlook'a (COM) bağlanıp posta klasörlerindeki mail sayısını ve okuma hızını ölçer. **Salt okunur**: mail göndermez,
silmez, değiştirmez; internete bağlanmaz; yalnızca exe yanına bir sonuç metni (frunner-outlook-sonuc.txt) yazar. Hesap adı/adres yazdırmaz (yalnızca sayılar).

Derleme: `dotnet publish tools/Frunner.OutlookProbe -c Release -r win-x64 -o artifacts/outlook-probe`
(tek dosya, .NET kurulumu gerekmez: `artifacts\outlook-probe\frunner-outlook-probe.exe`, ~36 MB)

Çalıştırma (iş bilgisayarında, Outlook açıkken ya da kapalıyken):

    frunner-outlook-probe.exe                 # varsayılan: en çok 50.000 satır / 90 sn
    frunner-outlook-probe.exe --max 200000 --seconds 300
    frunner-outlook-probe.exe --samples       # ilk 5 satırın konu/gönderen/tarih bilgisini EKRANA yazar (isteğe bağlı)

Çıktıyı (özet bölümü) paylaş; `--samples` kullanırsan içinde özel bilgi olabilir, paylaşmadan önce kontrol et.
