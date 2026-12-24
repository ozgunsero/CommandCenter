namespace CommandCenter.PhoneMirror;

/// <summary>Görüntünün ve pencerenin boyut hesapları.</summary>
public static class MirrorGeometry
{
    /// <summary>Oranı koruyarak alana sığan en büyük boyut.</summary>
    public static (double Width, double Height) Fit(double areaWidth, double areaHeight, int videoWidth, int videoHeight)
    {
        if (areaWidth <= 0 || areaHeight <= 0 || videoWidth <= 0 || videoHeight <= 0) return (0, 0);
        var scale = Math.Min(areaWidth / videoWidth, areaHeight / videoHeight);
        return (videoWidth * scale, videoHeight * scale);
    }

    /// <summary>Görüntü içindeki konum → telefonun görüntü noktası; dışarı taşan (sürüklerken) kenara sabitlenir.</summary>
    public static MirrorPoint ToPhone(double x, double y, double shownWidth, double shownHeight, int videoWidth, int videoHeight) => new(
        Math.Clamp((int)(x / shownWidth * videoWidth), 0, videoWidth - 1),
        Math.Clamp((int)(y / shownHeight * videoHeight), 0, videoHeight - 1), videoWidth, videoHeight);

    /// <summary>Pencere ilk açılınca: çalışma alanının yüksekliğinin %80'i ya da genişliğinin %70'i.</summary>
    public static (int Width, int Height) InitialClient(int videoWidth, int videoHeight, int workWidth, int workHeight, int barHeight)
    {
        var (w, h) = Fit(workWidth * 0.7, workHeight * 0.8 - barHeight, videoWidth, videoHeight);
        return ((int)Math.Round(w), (int)Math.Round(h) + barHeight);
    }

    /// <summary>
    /// Telefon dönünce: görüntünün uzun kenarı aynı kalır, pencere yeni yöne göre biçimlenir ve ekrana sığar.
    /// </summary>
    public static (int Width, int Height) RotatedClient(int clientWidth, int clientHeight, (int W, int H) before, (int W, int H) after,
        int workWidth, int workHeight, int barHeight)
    {
        var (w, h) = Fit(clientWidth, clientHeight - barHeight, before.W, before.H);
        var side = Math.Max(w, h);
        (w, h) = Fit(Math.Min(side, workWidth), Math.Min(side, workHeight - barHeight), after.W, after.H);
        return ((int)Math.Round(w), (int)Math.Round(h) + barHeight);
    }
}
