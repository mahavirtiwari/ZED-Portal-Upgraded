namespace Zed.Core.Faces;

/// <summary>
/// 2026-12-14 (the user: "Only the original picture captured from the camera in selfie section is allowed, not a computer or any
/// screen or some picture"): the punch takes a second selfie with the head turned slightly. A live head turns in depth: the
/// nose tip, which stands out of the face, moves across the face against the eyes and mouth. A photo on a screen or on paper is
/// flat: however it is held, tilted or moved, its points keep one plane, so the nose stays where the eyes and mouth put it
/// (the homography of the four of them predicts it). <see cref="Depth"/> is how far the nose left that prediction, as a share of
/// the distance between the eyes; below the Admin's minimum the punch is <see cref="FaceStatus.NotLive"/>.
/// <para>
/// A video of the person turning their head on a screen is not caught by this check (it would need a separate anti-spoofing
/// model); the flag and the selfie are there for the Admin's review.
/// </para>
/// </summary>
public static class FaceLiveness
{
    /// <summary>YuNet's landmark order: right eye, left eye, nose tip, right mouth corner, left mouth corner.</summary>
    private const int RightEye = 0, LeftEye = 1, Nose = 2, RightMouth = 3, LeftMouth = 4;

    /// <summary>
    /// The nose's move out of the plane of the eyes and mouth between the two shots (each the 10 landmark values, x and y), as a
    /// share of the eye distance of the turned shot; null when the landmarks are missing or degenerate. The four anchors (eyes,
    /// mouth corners) fix a homography exactly; a flat picture seen from any angle is one, so its nose lands where the homography
    /// puts it (up to the detector's few-pixel noise), while a live nose, standing out of that plane, does not.
    /// </summary>
    public static double? Depth(float[]? front, float[]? turned)
    {
        if (front is not { Length: >= 10 } || turned is not { Length: >= 10 }) return null;
        int[] anchors = [RightEye, LeftEye, RightMouth, LeftMouth];
        // Each shot in its own frame: origin at the anchors' centre, unit = the eye distance (keeps the system well conditioned).
        if (Frame(front) is not var (fx, fy, fs) || Frame(turned) is not var (tx, ty, ts)) return null;
        (double X, double Y) F(int i) => ((front[i * 2] - fx) / fs, (front[i * 2 + 1] - fy) / fs);
        (double X, double Y) T(int i) => ((turned[i * 2] - tx) / ts, (turned[i * 2 + 1] - ty) / ts);

        // h = [h0..h7] with X' = (h0 x + h1 y + h2) / (h6 x + h7 y + 1), Y' = (h3 x + h4 y + h5) / (h6 x + h7 y + 1).
        var a = new double[8, 9];
        var row = 0;
        foreach (var i in anchors)
        {
            var (x, y) = F(i);
            var (u, v) = T(i);
            double[] e1 = [x, y, 1, 0, 0, 0, -x * u, -y * u, u];
            double[] e2 = [0, 0, 0, x, y, 1, -x * v, -y * v, v];
            for (var c = 0; c < 9; c++)
            {
                a[row, c] = e1[c];
                a[row + 1, c] = e2[c];
            }
            row += 2;
        }
        if (Solve(a) is not { } h) return null;
        var (nx, ny) = F(Nose);
        var w = h[6] * nx + h[7] * ny + 1;
        if (Math.Abs(w) < 1e-6) return null;
        var (px, py) = ((h[0] * nx + h[1] * ny + h[2]) / w, (h[3] * nx + h[4] * ny + h[5]) / w);
        var (qx, qy) = T(Nose);
        return Math.Round(Math.Sqrt((qx - px) * (qx - px) + (qy - py) * (qy - py)), 4);
    }

    /// <summary>The anchors' centre and the eye distance of one shot; null when the eyes coincide.</summary>
    private static (double X, double Y, double Scale)? Frame(float[] p)
    {
        var cx = (p[RightEye * 2] + p[LeftEye * 2] + p[RightMouth * 2] + p[LeftMouth * 2]) / 4.0;
        var cy = (p[RightEye * 2 + 1] + p[LeftEye * 2 + 1] + p[RightMouth * 2 + 1] + p[LeftMouth * 2 + 1]) / 4.0;
        var eyes = Math.Sqrt(Math.Pow(p[RightEye * 2] - p[LeftEye * 2], 2) + Math.Pow(p[RightEye * 2 + 1] - p[LeftEye * 2 + 1], 2));
        return eyes < 1 ? null : (cx, cy, eyes);
    }

    /// <summary>Gaussian elimination with partial pivoting of an 8 x 9 augmented system; null when it is singular.</summary>
    private static double[]? Solve(double[,] a)
    {
        const int n = 8;
        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            for (var r = col + 1; r < n; r++) if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
            if (Math.Abs(a[pivot, col]) < 1e-9) return null;
            if (pivot != col) for (var c = 0; c <= n; c++) (a[col, c], a[pivot, c]) = (a[pivot, c], a[col, c]);
            for (var r = 0; r < n; r++)
            {
                if (r == col) continue;
                var f = a[r, col] / a[col, col];
                if (f == 0) continue;
                for (var c = col; c <= n; c++) a[r, c] -= f * a[col, c];
            }
        }
        var x = new double[n];
        for (var r = 0; r < n; r++) x[r] = a[r, n] / a[r, r];
        return x;
    }

    /// <summary>The second shot shows the same live face: a face, the same person as the first shot, turned in depth.</summary>
    public static FaceCheckResult Check(FaceFeatureResult front, FaceFeatureResult turned, double threshold, double minDepth, double frontScore)
    {
        if (!turned.Found) return new(turned.Problem == FaceStatus.Error ? FaceStatus.Error : FaceStatus.NotLive, frontScore);
        var same = OpenCvFaceMatcher.Cosine(OpenCvFaceMatcher.ToFloats(front.Feature)!, OpenCvFaceMatcher.ToFloats(turned.Feature)!);
        if (same < threshold) return new(FaceStatus.NotLive, frontScore);
        return Depth(front.Landmarks, turned.Landmarks) is { } depth && depth >= minDepth
            ? new(FaceStatus.Match, frontScore)
            : new(FaceStatus.NotLive, frontScore);
    }
}
