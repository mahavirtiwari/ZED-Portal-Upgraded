using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using OpenCvSharp;
using OpenCvSharp.Dnn;

namespace Zed.Core.Faces;

/// <summary>
/// 2026-12-04 (the user: face check of the punch-in / punch-out selfie, on our server, never a cloud API): the result of
/// comparing a selfie with the person's registered photo. Stored on the attendance row as text (FaceStatus column).
/// </summary>
public enum FaceStatus
{
    /// <summary>One face, the same person as the registered photo (cosine score at or above the Admin's threshold).</summary>
    Match,
    /// <summary>One face, below the threshold.</summary>
    Mismatch,
    /// <summary>No face found in the selfie.</summary>
    NoFace,
    /// <summary>More than one face of comparable size in the selfie.</summary>
    MultipleFaces,
    /// <summary>No registered photo (none uploaded, none on the training portal): not checked.</summary>
    NoReference,
    /// <summary>The engine failed (models missing, unreadable image): not checked, never blocks the punch.</summary>
    Error,
    /// <summary>
    /// 2026-12-14 (the user: a photo of a screen or a printed photo was accepted): the head-turned second shot did not show a live
    /// face (the face did not turn in depth, or the second shot is not the same face); see <see cref="FaceLiveness"/>.
    /// </summary>
    NotLive,
}

/// <summary>A comparison: the status and, when both faces were found, the cosine similarity (-1..1).</summary>
public sealed record FaceCheckResult(FaceStatus Status, double? Score = null);

/// <summary>
/// One image's face feature (SFace, 128 floats as 512 bytes), or why there is none (NoFace, MultipleFaces, Error). 2026-12-14:
/// with the face's five landmarks (YuNet: right eye, left eye, nose tip, right and left mouth corner; x, y each) for the
/// liveness check.
/// </summary>
public sealed record FaceFeatureResult(byte[]? Feature, FaceStatus? Problem, float[]? Landmarks = null)
{
    public bool Found => Feature is not null;
}

/// <summary>
/// Face detection and matching on the server (OpenCV YuNet + SFace, models in FaceModels\ beside the application). One
/// instance per process (singleton); thread-safe. Never throws: an engine failure answers <see cref="FaceStatus.Error"/>.
/// </summary>
public interface IFaceMatcher
{
    /// <summary>Compares two images (JPEG / PNG bytes): the registered photo and the selfie.</summary>
    FaceCheckResult Compare(byte[] reference, byte[] selfie, double threshold);

    /// <summary>The feature of the one face in the image (computed when the registered photo is uploaded).</summary>
    FaceFeatureResult Feature(byte[] image);

    /// <summary>Compares a stored feature (from <see cref="Feature"/>) with a selfie.</summary>
    FaceCheckResult CompareWithFeature(byte[] referenceFeature, byte[] selfie, double threshold);
}

/// <summary>
/// <see cref="IFaceMatcher"/> on OpenCvSharp: <c>FaceDetectorYN</c> (YuNet, face_detection_yunet_2023mar.onnx) finds the faces
/// and their five landmarks; the face is aligned to 112 x 112 and SFace (face_recognition_sface_2021dec.onnx) gives its
/// feature. OpenCvSharp 4.14 has no wrapper for OpenCV's <c>FaceRecognizerSF</c>, so its three steps are done here as OpenCV
/// does them (modules/objdetect/src/face_recognize.cpp): alignCrop (the similarity transform of the landmarks onto SFace's
/// template, warpAffine), feature (blobFromImage scale 1, swapRB, no mean; the network's 128 outputs) and match (cosine of
/// the L2-normalised features). Checked against OpenCV's own FaceRecognizerSF (Python) on 2026-12-04: same aligned pixels.
/// <para>
/// The models load on first use (not at start-up). Calls are serialised by a lock: OpenCV's networks are not safe for
/// concurrent use, and a check takes well under a second (punches are a few a minute at most).
/// </para>
/// </summary>
public sealed class OpenCvFaceMatcher : IFaceMatcher, IDisposable
{
    public const string DetectorFile = "face_detection_yunet_2023mar.onnx";
    public const string RecognizerFile = "face_recognition_sface_2021dec.onnx";
    public const int FeatureLength = 128;

    /// <summary>The detector's fixed input (OpenCvSharp's FaceDetectorYN cannot change it): images are letterboxed to it.</summary>
    private const int DetectSize = 640;
    /// <summary>Larger images are scaled down to this longest side first.</summary>
    private const int MaxSide = 1280;
    private const float ScoreThreshold = 0.8f;
    /// <summary>A second face counts only when its box is at least this share of the largest one (not a face far behind).</summary>
    private const double SecondFaceArea = 0.2;

    /// <summary>SFace's landmark template (112 x 112) and its mean, as in OpenCV.</summary>
    private static readonly double[,] Template =
    {
        { 38.2946, 51.6963 }, { 73.5318, 51.5014 }, { 56.0252, 71.7366 }, { 41.5493, 92.3655 }, { 70.7299, 92.2041 },
    };
    private const double TemplateMeanX = 56.0262, TemplateMeanY = 71.9008;

    private readonly string folder;
    private readonly ILogger log;
    private readonly Lock gate = new();
    private Engine? engine;
    private bool failed;

    public OpenCvFaceMatcher(string modelsFolder, ILogger<OpenCvFaceMatcher> log)
    {
        folder = modelsFolder;
        this.log = log;
    }

    /// <summary>The models beside the application (FaceModels\ in the output and publish folders).</summary>
    public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, "FaceModels");

    private sealed class Engine(FaceDetectorYN detector, Net recognizer) : IDisposable
    {
        public FaceDetectorYN Detector { get; } = detector;
        public Net Recognizer { get; } = recognizer;

        public void Dispose()
        {
            Detector.Dispose();
            Recognizer.Dispose();
        }
    }

    public FaceCheckResult Compare(byte[] reference, byte[] selfie, double threshold)
    {
        var r = Feature(reference);
        if (!r.Found) return new(r.Problem == FaceStatus.Error ? FaceStatus.Error : FaceStatus.NoReference);
        return CompareWithFeature(r.Feature!, selfie, threshold);
    }

    public FaceCheckResult CompareWithFeature(byte[] referenceFeature, byte[] selfie, double threshold)
    {
        if (ToFloats(referenceFeature) is not { } reference) return new(FaceStatus.NoReference);
        var s = Feature(selfie);
        if (!s.Found) return new(s.Problem!.Value);
        var score = Cosine(reference, ToFloats(s.Feature!)!);
        return new(score >= threshold ? FaceStatus.Match : FaceStatus.Mismatch, Math.Round(score, 4));
    }

    public FaceFeatureResult Feature(byte[] image)
    {
        if (image is not { Length: > 0 }) return new(null, FaceStatus.NoFace);
        try
        {
            // 2026-12-19 (security review M-12): the size from the header first (a small file can declare a huge picture), a
            // large JPEG decoded scaled down, and the decode outside the engine's lock (one upload no longer holds every punch).
            var mode = ImreadModes.Color;
            if (Mobile.ImageLimits.Header(image) is { } header)
            {
                var side = Math.Max(header.Width, header.Height);
                var reduce = !header.Jpeg ? 1 : side >= MaxSide * 8 ? 8 : side >= MaxSide * 4 ? 4 : side >= MaxSide * 2 ? 2 : 1;
                if (Mobile.ImageLimits.Pixels(header.Width, header.Height) / ((long)reduce * reduce) > Mobile.ImageLimits.MaxPixels)
                {
                    log.LogWarning("Face check: the image ({Width} x {Height}) is larger than the limit; not read", header.Width, header.Height);
                    return new(null, FaceStatus.Error);
                }
                mode = reduce switch { 8 => ImreadModes.ReducedColor8, 4 => ImreadModes.ReducedColor4, 2 => ImreadModes.ReducedColor2, _ => ImreadModes.Color };
            }
            using var decoded = Cv2.ImDecode(image, mode);
            if (decoded.Empty())
            {
                log.LogWarning("Face check: the image ({Bytes} bytes) could not be read", image.Length);
                return new(null, FaceStatus.Error);
            }
            using var img = Shrink(decoded);
            lock (gate)
            {
                if (Load() is not { } e) return new(null, FaceStatus.Error);
                // A photo stored on its side (orientation not applied): the other three turns, only when no face was found.
                foreach (var turn in new RotateFlags?[] { null, RotateFlags.Rotate90Clockwise, RotateFlags.Rotate90Counterclockwise, RotateFlags.Rotate180 })
                {
                    using var turned = turn is { } t ? Rotated(img, t) : img.Clone();
                    var faces = Detect(e, turned);
                    if (faces.Count == 0) continue;
                    if (faces.Count > 1) return new(null, FaceStatus.MultipleFaces);
                    return new(FeatureOf(e, turned, faces[0]), null, faces[0][4..14]);
                }
                return new(null, FaceStatus.NoFace);
            }
        }
        catch (Exception ex) when (ex is OpenCVException or OpenCvSharpException or DllNotFoundException or TypeInitializationException or BadImageFormatException or EntryPointNotFoundException or ArgumentException or InvalidOperationException)
        {
            log.LogError(ex, "Face check failed");
            return new(null, FaceStatus.Error);
        }
    }

    /// <summary>The engine, loaded once; null (logged once) when the models or the native library are missing.</summary>
    private Engine? Load()
    {
        if (engine is not null) return engine;
        if (failed) return null;
        try
        {
            var detector = Path.Combine(folder, DetectorFile);
            var recognizer = Path.Combine(folder, RecognizerFile);
            if (!File.Exists(detector) || !File.Exists(recognizer))
            {
                failed = true;
                log.LogError("Face check: the models are not in {Folder} ({Detector}, {Recognizer}); punches are recorded with face status Error",
                    folder, DetectorFile, RecognizerFile);
                return null;
            }
            var d = FaceDetectorYN.Create(detector, "", new Size(DetectSize, DetectSize), ScoreThreshold, 0.3f, 5000);
            var r = CvDnn.ReadNetFromOnnx(recognizer) ?? throw new InvalidOperationException("SFace model not readable.");
            engine = new Engine(d, r);
            log.LogInformation("Face check: models loaded from {Folder}", folder);
            return engine;
        }
        catch (Exception ex) when (ex is OpenCVException or OpenCvSharpException or DllNotFoundException or TypeInitializationException or BadImageFormatException or EntryPointNotFoundException or InvalidOperationException)
        {
            failed = true;
            log.LogError(ex, "Face check: the engine could not be loaded; punches are recorded with face status Error");
            return null;
        }
    }

    private static Mat Shrink(Mat img)
    {
        var side = Math.Max(img.Width, img.Height);
        if (side <= MaxSide) return img.Clone();
        var scale = (double)MaxSide / side;
        var resized = new Mat();
        Cv2.Resize(img, resized, new Size(Math.Max(1, (int)Math.Round(img.Width * scale)), Math.Max(1, (int)Math.Round(img.Height * scale))), 0, 0, InterpolationFlags.Area);
        return resized;
    }

    private static Mat Rotated(Mat img, RotateFlags turn)
    {
        var m = new Mat();
        Cv2.Rotate(img, m, turn);
        return m;
    }

    /// <summary>
    /// The faces (YuNet rows in <paramref name="img"/>'s coordinates: x, y, w, h, five landmarks, score), the largest first;
    /// a face far smaller than the largest one is left out.
    /// </summary>
    private static List<float[]> Detect(Engine e, Mat img)
    {
        var scale = (double)DetectSize / Math.Max(img.Width, img.Height);
        var w = Math.Clamp((int)Math.Round(img.Width * scale), 1, DetectSize);
        var h = Math.Clamp((int)Math.Round(img.Height * scale), 1, DetectSize);
        using var resized = new Mat();
        Cv2.Resize(img, resized, new Size(w, h), 0, 0, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
        using var boxed = new Mat();
        Cv2.CopyMakeBorder(resized, boxed, 0, DetectSize - h, 0, DetectSize - w, BorderTypes.Constant, Scalar.Black);
        using var found = new Mat();
        e.Detector.Detect(boxed, found);
        var rows = found.Empty() ? 0 : found.Rows;
        var faces = new List<float[]>(rows);
        for (var i = 0; i < rows; i++)
        {
            var row = new float[15];
            for (var c = 0; c < 15; c++) row[c] = found.At<float>(i, c);
            if (row[14] < ScoreThreshold) continue;
            for (var c = 0; c < 14; c++) row[c] = (float)(row[c] / scale);
            faces.Add(row);
        }
        faces.Sort((a, b) => (b[2] * b[3]).CompareTo(a[2] * a[3]));
        if (faces.Count > 1)
        {
            var largest = faces[0][2] * faces[0][3];
            faces.RemoveAll(f => f != faces[0] && f[2] * f[3] < largest * SecondFaceArea);
        }
        return faces;
    }

    /// <summary>alignCrop + feature of OpenCV's FaceRecognizerSF.</summary>
    private static byte[] FeatureOf(Engine e, Mat img, float[] face)
    {
        using var transform = SimilarityTransform(face);
        using var aligned = new Mat();
        Cv2.WarpAffine(img, aligned, transform, new Size(112, 112), InterpolationFlags.Linear);
        using var blob = CvDnn.BlobFromImage(aligned, 1.0, new Size(112, 112), new Scalar(0, 0, 0), swapRB: true, crop: false);
        e.Recognizer.SetInput(blob, "");
        using var output = e.Recognizer.Forward((string?)null);
        using var flat = output.Reshape(1, 1);
        if (flat.Total() != FeatureLength) throw new InvalidOperationException($"SFace answered {flat.Total()} values.");
        var values = new float[FeatureLength];
        for (var i = 0; i < FeatureLength; i++) values[i] = flat.At<float>(0, i);
        return ToBytes(values);
    }

    /// <summary>
    /// The least-squares similarity transform (rotation, uniform scale, translation) of the five landmarks onto SFace's
    /// template: OpenCV's getSimilarityTransformMatrix (Umeyama), in its closed form for two dimensions (no reflection).
    /// </summary>
    public static Mat SimilarityTransform(float[] face)
    {
        double sx = 0, sy = 0;
        for (var i = 0; i < 5; i++)
        {
            sx += face[4 + i * 2];
            sy += face[5 + i * 2];
        }
        sx /= 5;
        sy /= 5;
        double a = 0, b = 0, variance = 0;
        for (var i = 0; i < 5; i++)
        {
            var x = face[4 + i * 2] - sx;
            var y = face[5 + i * 2] - sy;
            var u = Template[i, 0] - TemplateMeanX;
            var v = Template[i, 1] - TemplateMeanY;
            a += x * u + y * v;
            b += x * v - y * u;
            variance += x * x + y * y;
        }
        if (variance <= 0) throw new InvalidOperationException("Degenerate face landmarks.");
        var p = a / variance;
        var q = b / variance;
        var tx = TemplateMeanX - (p * sx - q * sy);
        var ty = TemplateMeanY - (q * sx + p * sy);
        var m = new Mat(2, 3, MatType.CV_64FC1);
        m.Set(0, 0, p);
        m.Set(0, 1, -q);
        m.Set(0, 2, tx);
        m.Set(1, 0, q);
        m.Set(1, 1, p);
        m.Set(1, 2, ty);
        return m;
    }

    /// <summary>Cosine similarity of two features (each L2-normalised first, as OpenCV's match).</summary>
    public static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length && i < b.Length; i++)
        {
            dot += a[i] * (double)b[i];
            na += a[i] * (double)a[i];
            nb += b[i] * (double)b[i];
        }
        return na <= 0 || nb <= 0 ? 0 : dot / Math.Sqrt(na * nb);
    }

    public static byte[] ToBytes(float[] values) => MemoryMarshal.AsBytes(values.AsSpan()).ToArray();

    /// <summary>A stored feature as floats, or null when it is not one (wrong length).</summary>
    public static float[]? ToFloats(byte[]? bytes) =>
        bytes is { Length: FeatureLength * sizeof(float) } ? MemoryMarshal.Cast<byte, float>(bytes).ToArray() : null;

    public void Dispose()
    {
        lock (gate)
        {
            engine?.Dispose();
            engine = null;
        }
    }
}
