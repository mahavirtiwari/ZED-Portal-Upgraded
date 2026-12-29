using System.Globalization;

namespace Zed.Main.MobileApi.Tests;

/// <summary>A picture as the apps send it, taken so many minutes from now by the phone's clock (India's time).</summary>
internal static class PhotoTimes
{
    public static object At(double minutes) => new
    {
        photoId = "x1", name = "p", photo = AssessorTestHost.JpegBase64, latitude = "1", longitude = "2", comment = "c-x1", isPdf = false,
        timeStamp = DateTime.UtcNow.AddMinutes(330 + minutes).ToString("MMM dd, yyyy h:mm tt", CultureInfo.InvariantCulture),
    };
}
