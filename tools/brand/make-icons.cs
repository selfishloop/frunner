#:property TargetFramework=net10.0-windows
#:package System.Drawing.Common@10.0.0
// Logo kaynağından uygulama varlıklarını üretir: beyaz zemini saydam yapar, içeriğe kırpar, kare yapar;
// src/Frunner.App/Assets/logo.png (arama kutusu) ve app.ico (exe + tepsi; 16–256 px, PNG gömülü).
// Çalıştır (depo kökünde): dotnet run tools/brand/make-icons.cs
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

var root = Directory.GetCurrentDirectory();
using var source = new Bitmap(Path.Combine(root, "assets/brand/frunner-logo-kaynak.png"));
int w = source.Width, h = source.Height;
var px = new int[w * h];
var data = source.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
System.Runtime.InteropServices.Marshal.Copy(data.Scan0, px, 0, px.Length);
source.UnlockBits(data);

int A(int p) => (p >> 24) & 255; int R(int p) => (p >> 16) & 255; int G(int p) => (p >> 8) & 255; int B(int p) => p & 255;
bool Whiteish(int p) => A(p) < 16 || Math.Min(R(p), Math.Min(G(p), B(p))) >= 236;

// Zemin: kenardan erişilen beyazımsı pikseller (logonun içindeki açık renkler korunur).
var bg = new bool[w * h];
var queue = new Queue<int>();
for (int x = 0; x < w; x++) { queue.Enqueue(x); queue.Enqueue((h - 1) * w + x); }
for (int y = 0; y < h; y++) { queue.Enqueue(y * w); queue.Enqueue(y * w + w - 1); }
while (queue.Count > 0)
{
    int i = queue.Dequeue();
    if (bg[i] || !Whiteish(px[i])) continue;
    bg[i] = true;
    int x = i % w, y = i / w;
    if (x > 0) queue.Enqueue(i - 1); if (x < w - 1) queue.Enqueue(i + 1);
    if (y > 0) queue.Enqueue(i - w); if (y < h - 1) queue.Enqueue(i + w);
}

// Kenar yumuşatma: zemine 3 px'ten yakın logo pikselleri beyazdan ayrıştırılır (alfa = beyazdan en büyük sapma).
var outPx = new int[w * h];
int minX = w, minY = h, maxX = 0, maxY = 0;
for (int y = 0; y < h; y++)
for (int x = 0; x < w; x++)
{
    int i = y * w + x, p = px[i];
    if (bg[i]) { outPx[i] = 0; continue; }
    bool nearBg = false;
    for (int dy = -3; dy <= 3 && !nearBg; dy++)
    for (int dx = -3; dx <= 3 && !nearBg; dx++)
    {
        int xx = x + dx, yy = y + dy;
        if (xx >= 0 && yy >= 0 && xx < w && yy < h && bg[yy * w + xx]) nearBg = true;
    }
    int r = R(p), g = G(p), b = B(p), a = A(p);
    if (nearBg && A(p) == 255) // kaynak zaten yarı saydam kenar taşıyorsa ona dokunma
    {
        a = Math.Max(255 - r, Math.Max(255 - g, 255 - b));
        if (a < 8) { outPx[i] = 0; continue; }
        int Un(int c) => Math.Clamp((c - 255 * (255 - a) / 255) * 255 / a, 0, 255);
        (r, g, b) = (Un(r), Un(g), Un(b));
    }
    outPx[i] = (a << 24) | (r << 16) | (g << 8) | b;
    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
}

using var clean = new Bitmap(w, h, PixelFormat.Format32bppArgb);
var cd = clean.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
System.Runtime.InteropServices.Marshal.Copy(outPx, 0, cd.Scan0, outPx.Length);
clean.UnlockBits(cd);

// İçeriğe kırp, kare tuvale ortala (küçük boyutlarda logo alanı en büyük olsun; %2 kenar payı).
int cw = maxX - minX + 1, ch = maxY - minY + 1, side = (int)(Math.Max(cw, ch) * 1.04);
using var square = new Bitmap(side, side, PixelFormat.Format32bppArgb);
using (var gr = Graphics.FromImage(square))
{
    gr.Clear(Color.Transparent);
    gr.DrawImage(clean, new Rectangle((side - cw) / 2, (side - ch) / 2, cw, ch), new Rectangle(minX, minY, cw, ch), GraphicsUnit.Pixel);
}

byte[] Png(int size)
{
    using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using (var gr = Graphics.FromImage(bmp))
    {
        gr.Clear(Color.Transparent);
        gr.InterpolationMode = InterpolationMode.HighQualityBicubic;
        gr.PixelOffsetMode = PixelOffsetMode.HighQuality;
        gr.CompositingQuality = CompositingQuality.HighQuality;
        gr.DrawImage(square, new Rectangle(0, 0, size, size));
    }
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    return ms.ToArray();
}

var assets = Path.Combine(root, "src/Frunner.App/Assets");
Directory.CreateDirectory(assets);
File.WriteAllBytes(Path.Combine(assets, "logo.png"), Png(96));   // arama kutusunda 22 DIP; %400'e kadar keskin

// ICO: başlık + dizin + PNG gömülü girdiler (Windows Vista+ tüm boyutlarda PNG okur).
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
var images = sizes.Select(Png).ToArray();
using (var ico = new BinaryWriter(File.Create(Path.Combine(assets, "app.ico"))))
{
    ico.Write((ushort)0); ico.Write((ushort)1); ico.Write((ushort)sizes.Length);
    int offset = 6 + 16 * sizes.Length;
    for (int k = 0; k < sizes.Length; k++)
    {
        ico.Write((byte)(sizes[k] >= 256 ? 0 : sizes[k])); ico.Write((byte)(sizes[k] >= 256 ? 0 : sizes[k]));
        ico.Write((byte)0); ico.Write((byte)0); ico.Write((ushort)1); ico.Write((ushort)32);
        ico.Write(images[k].Length); ico.Write(offset);
        offset += images[k].Length;
    }
    foreach (var img in images) ico.Write(img);
}
Console.WriteLine($"köşe pikseli alfa={A(px[0])} · içerik {cw}x{ch} · logo.png + app.ico yazıldı");
