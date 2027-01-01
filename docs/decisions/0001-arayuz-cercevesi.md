# 0001 · Arayüz çerçevesi: WinUI 3 mü, WPF mi?

- Durum: **Kabul edildi** (2026-09-28): WinUI 3 + Native AOT
- Tarih: 2026-09-27
- Karar veren: Selfishloop

## Bağlam

Frunner'ın arayüzü kullanıcı oturumunda sürekli hazır bekleyen tek bir pencere. Başarısı üç şeye bağlı:
kısayoldan görünmeye kadar geçen süre, her tuş vuruşunda listenin güncellenme süresi ve boştaki bellek.
Diğer katmanlar (indeks servisi, eklentiler, SQLite, AI) iki seçenekte de aynı, bu yüzden karar sadece
arayüz katmanını etkiliyor.

| | WinUI 3 (Windows App SDK 2.5) | WPF (.NET 10) |
|---|---|---|
| Artısı | Yerleşik Fluent, Mica/Acrylic; Command Palette ile aynı yol; Microsoft'un önceliği | Bilinen teknoloji; olgun; pencere hileleri kolay; küçük dağıtım |
| Eksisi | Paketsiz dağıtımda runtime boyutu; pencere API'leri daha kısıtlı | Fluent teması yeni; modern görünüm için daha çok emek |

## Deneme

`spikes/` altındaki iki uygulama birebir aynı işi yapar ve aynı ortak kodu kullanır
(`Frunner.Spike.Shared`): aynı kısayol dinleyicisi (arka plan iş parçacığında `RegisterHotKey`),
aynı Başlat menüsü kataloğu, aynı Türkçe eşleştirici, aynı ölçüm kaydı. Fark sadece pencere ve liste.

### Ölçümler

| Metrik | Ne ölçer | Hedef (plan) |
|---|---|---|
| `startup_ms` | Süreç başlangıcından ilk çizilen kareye | Bilgi amaçlı (servis önceden açık kalacak) |
| `hotkey_ms` | Kısayola basış anından pencerenin ilk karesine | < 50 ms |
| `type_ms` | Tuş vuruşundan sonuç listesinin ilk karesine (arama dahil) | < 30 ms |
| `filter_ms` | Sadece arama hesaplaması (arayüzden bağımsız, kıyas için) | – |
| `ws_mb` / `private_mb` | 10 sn'de bir bellek | < 150 MB (arayüz + servis) |
| Yayın boyutu | `publish-spikes.ps1` çıktısı | Bilgi amaçlı |

"İlk kare" `CompositionTarget.Rendering` olayıyla ölçülür; iki çerçevede de aynı anlam, gerçek
ekrana basma bundan birkaç ms sonra olur.

### Protokol

1. `tools\publish-spikes.ps1` ile iki spike'ı Release olarak yayınla.
2. Her spike için 5 kez: exe'yi aç, açılınca kapat (Ctrl+Q). Soğuk açılış verisi toplanır.
3. Her spike için bir oturumda: 30 kez kısayolla aç/kapat, sonra 5 farklı sorguyu harf harf yaz
   (ör. `excel`, `satın`, `crdm`, `şartname`, `vs code`).
4. Aynı adımları `--stress 50000` ile tekrarla (liste ve arama yükü).
5. `tools\compare.ps1` çıktısını aşağıya yapıştır.
6. Nitel notlar: Mica/Acrylic görünümü, odak ve ön plana gelme sorunları, geliştirme rahatlığı,
   XAML hot reload, hata ayıklama.

## Karar ölçütü

1. `hotkey_ms` p95 ve `type_ms` p95 hedefi tutmayan seçenek elenir.
2. İkisi de tutarsa: fark %20'den küçükse görünüm ve geliştirme rahatlığı belirler;
   büyükse hızlı olan seçilir.
3. Bellek farkı 50 MB'ı aşarsa, bu da hız kadar ağırlık taşır.

## Sonuçlar

2026-09-28, Windows 11 Pro 26200, .NET SDK 10.0.401, Windows App SDK 2.5.1. Protokol elle değil
`tools\bench-spikes.ps1` ile uygulandı (SendInput ile sentetik kısayol ve harf harf yazma; sorgular
yukarıdaki beş sorgu, 30 kısayol açılışı, 5 soğuk açılış, normal ve `--stress 50000`). Bellek
oturum başına tek örnek (boştaki son örnek), bu yüzden kaba bir gösterge.

WPF ve WinUI (JIT): bench-20260928-004106. WinUI AOT: yazım denetimi kapatıldıktan sonraki
bench-20260928-005233 (bkz. bulgular).

| Metrik | WPF | WinUI JIT | WinUI AOT |
|---|---|---|---|
| `startup_ms` medyan | 550 | 559 | 356 |
| `hotkey_ms` p95 normal / stres | 28,2 / 20,4 | 22,8 / 23,1 | 24,1 / 23,8 |
| `type_ms` p95 normal / stres | 9,5 / 16,7 | 12,5 / 100,0 * | 11,6 / 18,8 |
| `filter_ms` p95 stres | 9,4 | 10,3 | 6,4 |
| `ws_mb` normal / stres | 144 / 175 | 171 / 201 | 142 / 164 |
| `private_mb` normal / stres | 80 / 109 | 119 / 159 | 130 / 151 |
| Yayın boyutu | 0,2 MB (.NET kurulu) | 151 MB | 145 MB |

\* Yazım denetimi açıkken; aşağıya bakın.

### Bulgular

- **İlk harf gecikmesi (WinUI):** Pencere kısayolla her gösterildikten sonraki ilk harf ~90–100 ms,
  ikincisi 35–58 ms sürüyordu (JIT ve AOT'ta, liste boyutundan bağımsız, her oturumda değil).
  Sebep TextBox'ın varsayılan açık `IsSpellCheckEnabled` ve `IsTextPredictionEnabled` özellikleri.
  İkisi kapatılınca ilk harf 9–18 ms'ye indi. Başlatıcıda bunlar zaten istenmez.
- **AOT:** Soğuk açılışı ~%35 kısaltıyor, WS belleği WPF'in altına indiriyor. Private bellek ve
  yayın boyutu değişmiyor (ikisi de ağırlıkla XAML / Windows App Runtime'dan geliyor).
- **Paketsiz yayın:** `EnableMsixTooling` olmadan uygulamanın .pri dosyası çıktıya gelmiyor ve
  uygulama açılışta Microsoft.UI.Xaml.dll içinde çöküyor.
- **AOT tuzağı:** `AllowUnsafeBlocks` kapalıyken CsWinRT, `ItemsSource`'a verilen
  `List<LaunchItem>` için arayüz kodunu sessizce üretmiyor; atama çalışma anında
  `ArgumentException` fırlatıyor. Uyarı ancak `CsWinRTAotWarningLevel=2` ile görünüyor (CsWinRT1030).
- **AOT derleme ortamı:** MSVC bağlayıcısı gerekiyor (VS Build Tools, C++ iş yükü). vcvarsall.bat
  vswhere.exe'yi PATH'te aradığı için `publish-spikes.ps1` Installer klasörünü PATH'e ekliyor.

### Ölçüte göre değerlendirme

1. İki seçenek de `hotkey_ms` ve `type_ms` p95 hedeflerini tutuyor; eleme yok.
2. Hız farkı küçük ve karışık: kısayolda WinUI, tuşta WPF 2–4 ms önde.
3. Private bellek farkı stres modunda 42 MB (WPF 109, WinUI AOT 151), 50 MB eşiğinin altında.

Kural bu durumda kararı görünüm ve geliştirme rahatlığına bırakıyor. Belirleyici ek ölçüt: arayüz
sürecinin Native AOT ile derlenebilmesi isteniyor. WPF .NET 10'da AOT (ve trimming) desteklemiyor.

## Karar

**WinUI 3 + Native AOT** (2026-09-28, Selfishloop).

Sonuçları:
- TextBox'larda `IsSpellCheckEnabled` / `IsTextPredictionEnabled` kapalı olacak.
- Projede `AllowUnsafeBlocks` açık, `CsWinRTAotWarningLevel=2` ile gelen AOT uyarıları hata sayılmalı.
- Derleme makinesinde VS Build Tools (C++) gerekiyor.
- Yayın boyutu (~145 MB) Windows App SDK metapaketi yerine yalnızca WinUI + Foundation bileşen
  paketleriyle küçültülmeye çalışılacak.
- Private bellek (stres 151 MB) tek başına arayüz+servis bütçesini (150 MB) dolduruyor; v0.1'de
  bellek ayrıca izlenecek.
