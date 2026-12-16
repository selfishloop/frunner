# frunner-extract — görev tanımı (Rust)

Tarih: 2026-10-29. Durum: YAPILMADI. Bu belge yeni bir Rust oturumuna verilmek üzere yazıldı.

## Amaç
Frunner'ın dosya içeriği aramasına (FDB, bkz. `C:\Users\Serkan\Documents\ChatGPT\fdb`) metin besleyen çıkarıcı.
Bir dosya yolunu alır, arama için düz metin döndürür. Rust, ayrı küçük bir exe: `frunner-extract.exe`.
Neden Rust: düşük bellek (çalışma zamanı yok, akışlı okuma), SDB/FDB ile aynı araç zinciri, PDF için yerel crate.

## Kapsam
- v1: metin/kod dosyaları, docx, xlsx, pptx.
- v1.1: PDF (ayrı karar, aşağıda "PDF planı").
- Yok: OCR, eski .doc/.xls/.rtf (sonra), arama, indeks yazma, dosya izleme (bunlar SDB/FDB/Frunner'ın işi).

## Hedefler (ölçülecek)
- İşçi süreç: tepe özel bellek ≤ 20 MiB (200 KB metin sınırında, tipik docx/xlsx), boşta işi yok (süreç iş bitince kapanır).
- Hız: metin/kod ≥ 5.000 dosya/sn (sıcak), docx ≤ 5 ms, xlsx 5000×8 hücre ≤ 30 ms (tek iş parçacığı). Referans C# ölçümleri bunlar; geçilmeli.
- Belge başına metin sınırı: 200.000 UTF-8 bayt (varsayılan, ayarlanır). FDB giriş sınırı 256 KiB.
- Hata fırlatmaz: bozuk/kilitli/şifreli dosya `Failed` döner; panik yakalanır, süreç çökmez (ama denetçi çökmeye de hazır olmalı).

## Çıkarma kuralları (C# referansı: `docs/extract/reference-csharp/*.cs.txt`)
Referans kod ve 20 testin yazılı hali oradadır; davranış birebir korunmalı.

Ortak (TextSink):
- Boşluk dizileri tek boşluğa iner, en çok 2 ardışık satır sonu, kontrol karakterleri / U+FEFF / U+FFFD atılır.
- Sınır UTF-8 bayt ile sayılır; surrogate çifti bölünmez, Türkçe harfler (ş,ğ,ı,İ…) 2 bayt sayılır.
- Sınır dolunca okumayı bırak (akışlı), `truncated = true`.

Düz metin / kod:
- Okunacak miktar min(dosya, sınır*4+16) bayt (boşluk ağırlıklı dosyada da sınır dolsun).
- BOM: UTF-8, UTF-16LE, UTF-16BE. BOM yoksa: ilk 8 KB'ta NUL varsa `Unsupported("ikili")`.
- Katı UTF-8; olmazsa Windows-1254 (`encoding_rs`). Kontrol karakteri oranı > %2 ise ikili sayılır.
- Boş (yalnız boşluk) → `Empty`.
- Desteklenen uzantılar listesi: referanstaki `TextExt` (txt md csv ini json yaml xml html cs ts js py rs go … ~55).
- `~$` ile başlayan dosya adları (Office kilit dosyası) desteklenmez.

docx: `word/document.xml`; `w:t` metni; `w:tab`→TAB, `w:br`/`w:cr`→satır sonu, `w:p` bitişi→satır sonu (boş `w:p` de); `w:delText` ve `w:instrText` ATLANIR. Parça yoksa `Failed`.
pptx: `ppt/slides/slideN.xml` doğal sayı sırasıyla (slide2 < slide10), sonra `ppt/notesSlides/notesSlideN.xml`; `a:t`, `a:br`, `a:p` bitişi; slayt arasına boş satır.
xlsx: önce sayfa adları (`xl/workbook.xml` `sheet@name`), sonra `sharedStrings.xml`, sonra `xl/worksheets/sheetN.xml` sırayla.
  Hücre: `t=s` paylaşılan dize, `inlineStr` `is/t`, `str`/`d` değer, sayı (t yok/n) yalnız ≤ 20 karakter değer; `b` ve `e` atlanır. Hücre sonrası TAB, satır sonu satır sonu.
  Paylaşılan dizede `rPh` (fonetik) ATLANIR; paylaşılan dize toplamı ≤ 16 Mi karakter.
Güvenlik: zip parçası açılmış boyutu ≤ 128 MiB (aşılırsa bozuk), office dosyası ≤ 256 MiB (`TooLarge`), XML'de DTD YASAK (varlık genişletme yok) → `Failed`. Şifreli docx (OLE, zip değil) → `Failed("bozuk ya da şifreli")`.

Durumlar: `Ok | Empty | Unsupported | TooLarge | Failed(neden)`. Neden metinleri Türkçe, kısa ("dosya yok", "erişim yok", "okunamadı (kilitli olabilir)", "bozuk XML"…).
Dosya açarken paylaşım: okuma + yazma + silme paylaşımı (Windows'ta açık Word dosyası okunabilsin).

## Arayüz
1. Kütüphane (crate `frunner_extract`): `extract(path, cap_bytes, cancel) -> ExtractResult { status, text, truncated, reason }`. İptal belirteci akış döngülerinde (≈1000 adımda bir) kontrol edilir.
2. İkili (`frunner-extract.exe`): uzun ömürlü işçi. stdin/stdout çerçeveli ikili protokol:
   - İstek: `u32 yol_bayt_uzunluğu` + UTF-8 yol + `u32 cap_bayt`.
   - Cevap: `u8 durum`, `u8 truncated`, `u32 neden_uzunluğu` + UTF-8 neden, `u32 metin_uzunluğu` + UTF-8 metin.
   - stdin kapanınca çıkar. Hatalı çerçevede çıkış kodu ≠ 0.
   - Kendini düşük önceliğe alır (BELOW_NORMAL + arka plan disk modu).
3. Denetçi (süre sınırı, öldürüp yeniden başlatma, N dosyada bir yenileme, bellek tavanı için Job Object, "başarısız" kaydı) AYRI parça. Nerede yaşayacağı açık: Frunner.exe içinde (C#) ya da Rust. Bu oturumda önce işçi + kütüphane yapılır; denetçi kararı sonra.

## Testler
Referanstaki 20 testin Rust karşılığı: UTF-8 Türkçe, Windows-1254, UTF-16 BOM, ikili dosya, bilinmeyen uzantı, `~$` dosyaları, boşluk sadeleştirme, sınır (surrogate + Türkçe harf), büyük dosyada yalnız baş okunur, boş dosya, docx (paragraf/sekme, instrText/delText atlanır), xlsx (paylaşılan/inline/sayı/rPh/sayfa adları), pptx sırası, docx sınırı, bozuk/OLE zip, belge parçası yok, DTD reddi, olmayan dosya, iptal.
Ek: çerçeveli protokol (kısa/bozuk çerçeve), panik yakalama, bellek tavanı altında büyük xlsx.
Eşdeğerlik: aynı klasörde C# referansı ile Rust çıktısı karşılaştırılacaksa referans kod bu klasörde yalnızca metin olarak duruyor (derlenmez); gerekirse Rust çıktısını elle seçilmiş altın dosyalarla karşılaştır.

## Ölçüm aracı
`extract-bench`: klasör(ler) gez, uzantıya göre dosya/sn ve süre dökümü, en yavaş 10, hata nedenleri, tepe bellek. Çıktı yalnız konsola; dosya içeriği ve yolları hiçbir yere kaydedilmez (özel belgeler).
Not (C# deneyimi): ilk soğuk koşu 100 kat yavaş olabilir (disk + virüs taraması; bazı küçük .cmd dosyaları 7-10 sn sürdü). Bu yüzden süre sınırı şart; ölçümü sıcak/soğuk ayrı raporla.

## PDF planı (v1.1)
Adaylar: `pdf_oxide` (MIT/Apache-2.0, genç, v0.3.x; iddiaları kendi ölçümü), `pdfium-render` (sağlam, Pdfium ikilisi taşımak gerekir), `pdf-extract` (basit, karmaşık dizilimde zayıf). IFilter güvenilmez, yedek bile değil.
Karar ölçümle: iş bilgisayarından 100-200 gerçek PDF (şartname, teklif, fatura) → her aday için Türkçe karakter doğruluğu (ş ğ ı İ ö ç ü), metin sırası, hız, tepe bellek, çökme/askıda kalma sayısı, ikili boyutu. Taranmış (görüntü) PDF'ler metinsizdir → `Empty`; OCR kapsam dışı.
Bu makinede yalnız 4 PDF var; gerçek ölçüm iş bilgisayarında.

## Teslimler
1. crate + testler (metin, docx, xlsx, pptx) 2. işçi ikilisi + protokol testi 3. extract-bench ve ilk ölçüm raporu (bellek, hız) 4. PDF karşılaştırma raporu 5. FDB'ye besleme için C#/Rust denetçi önerisi.
Depo yeri: sdb çalışma alanında yeni crate ya da ayrı depo — oturum başında Serkan'a sor.
