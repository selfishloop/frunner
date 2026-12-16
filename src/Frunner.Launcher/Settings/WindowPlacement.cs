namespace Frunner.Launcher.Settings;

public static class WindowPlacement
{
    /// <summary>Kayıtlı konum başka/çıkarılmış bir ekrana ya da kenarın dışına düşerse pencereyi çalışma alanına sokar.</summary>
    public static (int X, int Y) ClampToArea(int x, int y, int width, int height, int areaX, int areaY, int areaWidth, int areaHeight)
    {
        int cx = Math.Clamp(x, areaX, Math.Max(areaX, areaX + areaWidth - width));
        int cy = Math.Clamp(y, areaY, Math.Max(areaY, areaY + areaHeight - height));
        return (cx, cy);
    }
}
