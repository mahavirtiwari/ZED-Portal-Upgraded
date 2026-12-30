package org.qcin.zed.shared

import android.content.ContentResolver
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.BitmapRegionDecoder
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ImageDecoder
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Rect
import android.net.Uri
import android.os.Build
import android.util.Base64
import android.util.Log
import androidx.annotation.RequiresApi
import androidx.exifinterface.media.ExifInterface
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.UUID

/**
 * The legacy photo pipeline (ZED_MSME_Bronze global/PhotoCaptureHelper.kt and global/Utils.kt): captured photos are
 * scaled, turned upright, stamped, compressed, named and stored as before:
 *
 *  1. the image is decoded, at most IMAGE_MAX_DIMENSION (1080) on the longer side, aspect kept
 *  2. turned by ExifInterface.TAG_ORIENTATION of the source (rotations and mirrored selfies)
 *  3. stamp in blue: time "MMM dd, yyyy h:mm a" (Locale.ENGLISH), "Lat: <lat>," and "Long: <long>" on three lines at the
 *     top left, only when both coordinates are present
 *  4. base64 (NO_WRAP) of the bitmap as JPEG quality 75 (Utils.getBitmapString, stored in photos_table.photo)
 *  5. file filesDir/<UUID>.jpg, JPEG quality 100 (copyImage)
 *
 * Fixed 2026-12-04 ("there should be no bug" whatever the camera mode):
 *  - the legacy MediaStore.Images.Media.getBitmap decoded the full photo first: 48-200 MP ("full size" mode, 8000-16000
 *    px) needs 190-770 MB and ran out of memory, so the photo was dropped. The photo is now decoded with inSampleSize
 *    close to the target size (bounds read first), and a smaller sample is tried again if memory still runs out.
 *  - other apps' content (gallery, Google Photos cloud items) is copied once to the cache, then read from there: one
 *    download, and a seekable file for the EXIF orientation.
 *  - HEIC/HEIF or anything BitmapFactory cannot read goes through ImageDecoder (Android 9+), which turns it upright.
 *  - all 8 EXIF orientations (mirrored front-camera photos included), transparent PNGs on white, an unwritable or empty
 *    file or an empty JPEG is a failure (never a photo row without an image).
 *  - the stamp keeps its legacy 20 px on a 1080 px photo, in proportion on the 1280 px inline photo, and is shrunk only
 *    when the longest line would run past the right edge (narrow images).
 */
object PhotoPipeline {
    private const val TAG = "ZedPhotoPipeline"
    const val IMAGE_MAX_DIMENSION = 1080
    const val STAMP_TEXT_SIZE = 20f
    const val STAMP_X = 20f
    const val STAMP_Y_OFFSET = 15f
    const val PREVIEW_JPEG_QUALITY = 75
    const val FILE_JPEG_QUALITY = 100

    /** The largest inSampleSize tried when memory runs out (16000 px / 64 = 250 px). */
    private const val MAX_SAMPLE = 64

    /** Capture and pick files older than this are left-overs (the app was closed while the camera was open). */
    private const val STALE_FILE_MS = 60L * 60L * 1000L
    private const val CAPTURE_PREFIX = "Geostat_"
    private const val PICK_PREFIX = "Pick_"

    data class Result(val photoPath: String, val base64: String, val timeStamp: String, val width: Int, val height: Int)

    /**
     * The older pipeline of the site assessor and consultant apps (BaseActivity.displayImageWithUri + getBitmapString):
     * the same decode, at most BARCODE_IMAGE_MAX_DIMENSION (1280), the same orientation and stamp, then base64 (DEFAULT,
     * i.e. wrapped every 76 characters) of JPEG quality 75. No file is kept: the photo lives in the app's JSON as base64.
     */
    const val INLINE_MAX_DIMENSION = 1280

    data class InlineResult(val base64: String, val timeStamp: String, val width: Int, val height: Int)

    /** BaseActivity.getCurrentTimeStamp (the auto-time check is done in JS before capturing). A new format per call:
     *  SimpleDateFormat is not thread safe and every photo is processed on its own thread. */
    fun currentTimeStamp(): String = try {
        SimpleDateFormat("MMM dd, yyyy h:mm a", Locale.ENGLISH).format(Date(System.currentTimeMillis()))
    } catch (e: Exception) {
        ""
    }

    /** Utils.getSharedCacheDir. */
    fun sharedCacheDir(context: Context): File {
        val folder = File(context.cacheDir, "SharedDocs")
        if (!folder.exists()) folder.mkdir()
        return folder
    }

    /** Utils.createImageFile: cacheDir/SharedDocs/Geostat_yyyyMMdd_HHmmss_<random>.jpg. */
    @Throws(IOException::class)
    fun createImageFile(context: Context): File {
        val timeStamp = SimpleDateFormat("yyyyMMdd_HHmmss", Locale.ENGLISH).format(Date())
        return File.createTempFile(CAPTURE_PREFIX + timeStamp + "_", ".jpg", sharedCacheDir(context))
    }

    /**
     * Removes capture and pick files left in the cache for more than an hour: when the phone closes the app while the
     * camera is open (low memory, big photos), the photo the camera wrote never reaches a screen.
     */
    fun deleteStaleFiles(context: Context) {
        try {
            val before = System.currentTimeMillis() - STALE_FILE_MS
            sharedCacheDir(context).listFiles()?.forEach { f ->
                if ((f.name.startsWith(CAPTURE_PREFIX) || f.name.startsWith(PICK_PREFIX)) && f.lastModified() < before) f.delete()
            }
        } catch (e: Exception) {
            Log.w(TAG, e.message ?: "clean-up failed")
        }
    }

    fun process(context: Context, uri: Uri, latitude: String?, longitude: String?): Result? =
        withSource(context, uri) { src ->
            val stamp = currentTimeStamp()
            val bitmap = loadUpright(context, src, IMAGE_MAX_DIMENSION) ?: return@withSource null
            drawStamp(bitmap, latitude, longitude, stamp)
            val base64 = getBitmapString(bitmap)
            if (base64.isNullOrEmpty()) return@withSource null
            val path = saveJpeg(context, bitmap) ?: return@withSource null
            Result(path, base64, stamp, bitmap.width, bitmap.height)
        }

    fun processInline(context: Context, uri: Uri, latitude: String?, longitude: String?, quality: Int = PREVIEW_JPEG_QUALITY): InlineResult? =
        withSource(context, uri) { src ->
            val stamp = currentTimeStamp()
            val bitmap = loadUpright(context, src, INLINE_MAX_DIMENSION) ?: return@withSource null
            drawStamp(bitmap, latitude, longitude, stamp)
            val stream = ByteArrayOutputStream()
            if (!bitmap.compress(Bitmap.CompressFormat.JPEG, quality.coerceIn(1, 100), stream) || stream.size() == 0) {
                return@withSource null
            }
            val base64 = Base64.encodeToString(stream.toByteArray(), Base64.DEFAULT)
            InlineResult(base64, stamp, bitmap.width, bitmap.height)
        }

    /**
     * 2026-12-30, "is it the real thing or a picture of a screen" (packages/shared/src/photo/realPicture.ts, which does all the
     * judging): the photo upright in grey, at most [maxSize] on the longer side, one byte per pixel in rows; a [detailSize]
     * square of its middle at full resolution (empty when the format cannot be read in parts); and the 35 mm focal length of
     * the EXIF data (0 when not given).
     */
    data class GreyResult(val grey: ByteArray, val width: Int, val height: Int, val detail: ByteArray, val detailSize: Int, val focal35: Int)

    fun grey(context: Context, uri: Uri, maxSize: Int, detailSize: Int): GreyResult? =
        withSource(context, uri) { src ->
            val exif = readExif(context, src)
            val bitmap = loadUpright(context, src, maxSize) ?: return@withSource null
            val width = bitmap.width
            val height = bitmap.height
            val grey = greyOf(bitmap)
            bitmap.recycle()
            val detail = middleOf(src, detailSize, orientationOf(exif))
            GreyResult(grey, width, height, detail, if (detail.isEmpty()) 0 else detailSize, exif?.getAttributeInt(ExifInterface.TAG_FOCAL_LENGTH_IN_35MM_FILM, 0) ?: 0)
        }

    private fun greyOf(bitmap: Bitmap): ByteArray {
        val w = bitmap.width
        val h = bitmap.height
        val px = IntArray(w * h)
        bitmap.getPixels(px, 0, w, 0, 0, w, h)
        return ByteArray(px.size) { i ->
            val c = px[i]
            ((((c shr 16) and 255) * 77 + ((c shr 8) and 255) * 150 + (c and 255) * 29) shr 8).toByte()
        }
    }

    /** The middle [size] x [size] pixels of the photo as taken, turned upright; empty when they cannot be read alone. */
    private fun middleOf(src: Source, size: Int, orientation: Int): ByteArray = try {
        @Suppress("DEPRECATION")
        val decoder = src.open().use { BitmapRegionDecoder.newInstance(it, false) }
        if (decoder == null || size <= 0 || decoder.width < size || decoder.height < size) {
            decoder?.recycle()
            ByteArray(0)
        } else {
            val left = (decoder.width - size) / 2
            val top = (decoder.height - size) / 2
            val part = decoder.decodeRegion(Rect(left, top, left + size, top + size), null)
            decoder.recycle()
            if (part == null) ByteArray(0) else greyOf(applyOrientation(part, orientation))
        }
    } catch (e: Exception) {
        Log.w(TAG, e.message ?: "middle of the photo not read")
        ByteArray(0)
    }

    // ---- Reading the source -------------------------------------------------------------------------------------

    /** Where the image is read from: a local file (ours, or a copy of another app's content), else the uri itself. */
    private class Source(private val context: Context, val uri: Uri, val file: File?) {
        fun open(): InputStream =
            if (file != null) FileInputStream(file)
            else context.contentResolver.openInputStream(uri) ?: throw IOException("Unable to read the photo")
    }

    /** Runs [block] on the photo's source; a copy made of another app's content is deleted afterwards. */
    private fun <T> withSource(context: Context, uri: Uri, block: (Source) -> T?): T? {
        var temp: File? = null
        try {
            val file: File? = when {
                uri.scheme == null || uri.scheme == ContentResolver.SCHEME_FILE -> uri.path?.let { File(it) }
                // Our own FileProvider (the camera's output): a local file already, read as it is.
                uri.authority == context.packageName + ".fileprovider" -> null
                else -> {
                    temp = copyToCache(context, uri)
                    temp
                }
            }
            return block(Source(context, uri, file))
        } catch (e: OutOfMemoryError) {
            Log.e(TAG, "out of memory processing the photo")
            return null
        } catch (e: Exception) {
            Log.e(TAG, e.message ?: "photo processing failed")
            return null
        } finally {
            temp?.delete()
        }
    }

    /** The content copied to cacheDir/SharedDocs/Pick_*.tmp; null when it cannot be copied (then it is read directly). */
    private fun copyToCache(context: Context, uri: Uri): File? {
        var file: File? = null
        return try {
            val input = context.contentResolver.openInputStream(uri) ?: return null
            val f = File.createTempFile(PICK_PREFIX, ".tmp", sharedCacheDir(context))
            file = f
            input.use { inp -> FileOutputStream(f).use { out -> inp.copyTo(out, 64 * 1024) } }
            if (f.length() > 0L) f else {
                f.delete()
                null
            }
        } catch (e: Exception) {
            Log.w(TAG, e.message ?: "copy failed")
            file?.delete()
            null
        }
    }

    // ---- Decoding -----------------------------------------------------------------------------------------------

    /**
     * The photo decoded close to [maxSize] (never the full-resolution bitmap), scaled to at most [maxSize] on the longer
     * side with its aspect kept, turned upright, mutable and opaque. Null when the image cannot be read.
     */
    private fun loadUpright(context: Context, src: Source, maxSize: Int): Bitmap? {
        var decoded: Bitmap? = null
        var upright = false
        val bounds = readBounds(src)
        if (bounds != null) decoded = decodeSampled(src, bounds.first, bounds.second, maxSize)
        if (decoded == null && Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            decoded = decodeWithImageDecoder(context, src, maxSize)
            upright = decoded != null // ImageDecoder applies the EXIF orientation itself
        }
        val bitmap: Bitmap = decoded ?: return null
        val dim = getAspectRatio(bitmap.width, bitmap.height, maxSize).split(",")
        val w = dim[0].toInt().coerceAtLeast(1)
        val h = dim[1].toInt().coerceAtLeast(1)
        var out = bitmap
        if (w != bitmap.width || h != bitmap.height) {
            out = Bitmap.createScaledBitmap(bitmap, w, h, true)
            if (out !== bitmap) bitmap.recycle()
        }
        if (!upright) out = applyOrientation(out, readOrientation(context, src))
        return mutableOpaque(out)
    }

    /** The image's width and height without decoding it; null when BitmapFactory cannot read it. */
    private fun readBounds(src: Source): Pair<Int, Int>? = try {
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        src.open().use { BitmapFactory.decodeStream(it, null, o) }
        if (o.outWidth > 0 && o.outHeight > 0) Pair(o.outWidth, o.outHeight) else null
    } catch (e: Exception) {
        null
    }

    /** The largest power of 2 that keeps the decoded longer side at or above [maxSize] (no upscaling afterwards). */
    fun sampleSize(width: Int, height: Int, maxSize: Int): Int {
        val longSide = maxOf(width, height)
        var sample = 1
        while (longSide / (sample * 2) >= maxSize) sample *= 2
        return sample
    }

    private fun decodeSampled(src: Source, width: Int, height: Int, maxSize: Int): Bitmap? {
        var sample = sampleSize(width, height, maxSize)
        while (sample <= MAX_SAMPLE) {
            try {
                val o = BitmapFactory.Options().apply {
                    inSampleSize = sample
                    inPreferredConfig = Bitmap.Config.ARGB_8888
                }
                return src.open().use { BitmapFactory.decodeStream(it, null, o) }
            } catch (e: OutOfMemoryError) {
                System.gc()
                sample *= 2
            }
        }
        return null
    }

    /** HEIC/HEIF and the other formats BitmapFactory cannot read; the result is already upright. */
    @RequiresApi(Build.VERSION_CODES.P)
    private fun decodeWithImageDecoder(context: Context, src: Source, maxSize: Int): Bitmap? = try {
        val file = src.file
        val source = if (file != null) ImageDecoder.createSource(file) else ImageDecoder.createSource(context.contentResolver, src.uri)
        ImageDecoder.decodeBitmap(source, ImageDecoder.OnHeaderDecodedListener { decoder, info, _ ->
            decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
            decoder.isMutableRequired = true
            val sample = sampleSize(info.size.width, info.size.height, maxSize)
            if (sample > 1) decoder.setTargetSampleSize(sample)
        })
    } catch (e: OutOfMemoryError) {
        System.gc()
        null
    } catch (e: Exception) {
        Log.e(TAG, e.message ?: "ImageDecoder failed")
        null
    }

    // ---- Orientation --------------------------------------------------------------------------------------------

    private fun readOrientation(context: Context, src: Source): Int = orientationOf(readExif(context, src))

    private fun orientationOf(exif: ExifInterface?): Int =
        exif?.getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL) ?: ExifInterface.ORIENTATION_NORMAL

    /** The EXIF data from the file, else a file descriptor (seekable: HEIF, PNG, WebP), else a stream. */
    private fun readExif(context: Context, src: Source): ExifInterface? {
        var exif: ExifInterface? = null
        try {
            val file = src.file
            exif = if (file != null) {
                ExifInterface(file.absolutePath)
            } else {
                context.contentResolver.openFileDescriptor(src.uri, "r")?.use { ExifInterface(it.fileDescriptor) }
            }
        } catch (e: Exception) {
            // not seekable: read as a stream below
        }
        if (exif == null) {
            exif = try {
                src.open().use { ExifInterface(it) }
            } catch (e: Exception) {
                null
            }
        }
        return exif
    }

    /** All 8 EXIF orientations (rotations, and the mirrored ones some front cameras write). */
    private fun applyOrientation(bitmap: Bitmap, orientation: Int): Bitmap {
        val m = Matrix()
        when (orientation) {
            ExifInterface.ORIENTATION_ROTATE_90 -> m.setRotate(90f)
            ExifInterface.ORIENTATION_ROTATE_180 -> m.setRotate(180f)
            ExifInterface.ORIENTATION_ROTATE_270 -> m.setRotate(270f)
            ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> m.setScale(-1f, 1f)
            ExifInterface.ORIENTATION_FLIP_VERTICAL -> {
                m.setRotate(180f)
                m.postScale(-1f, 1f)
            }
            ExifInterface.ORIENTATION_TRANSPOSE -> {
                m.setRotate(90f)
                m.postScale(-1f, 1f)
            }
            ExifInterface.ORIENTATION_TRANSVERSE -> {
                m.setRotate(270f)
                m.postScale(-1f, 1f)
            }
            else -> return bitmap
        }
        val turned = Bitmap.createBitmap(bitmap, 0, 0, bitmap.width, bitmap.height, m, true)
        if (turned !== bitmap) bitmap.recycle()
        return turned
    }

    /** A mutable ARGB_8888 bitmap (the stamp needs one) with any transparency on white (JPEG has no alpha). */
    private fun mutableOpaque(bitmap: Bitmap): Bitmap {
        if (bitmap.isMutable && !bitmap.hasAlpha() && bitmap.config == Bitmap.Config.ARGB_8888) return bitmap
        val out = Bitmap.createBitmap(bitmap.width, bitmap.height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(out)
        canvas.drawColor(Color.WHITE)
        canvas.drawBitmap(bitmap, 0f, 0f, null)
        bitmap.recycle()
        return out
    }

    // ---- Stamp and output ---------------------------------------------------------------------------------------

    private fun drawStamp(bitmap: Bitmap, latitude: String?, longitude: String?, curTime: String) {
        if (latitude == null || longitude == null) return
        try {
            val lines = listOf(curTime, "Lat: $latitude,", "Long: $longitude")
            val paint = Paint(Paint.ANTI_ALIAS_FLAG)
            paint.color = Color.BLUE
            paint.style = Paint.Style.FILL
            // 20 px on the 1080 px photo as before, in proportion to the longer side (portrait and landscape alike).
            paint.textSize = maxOf(STAMP_TEXT_SIZE, maxOf(bitmap.width, bitmap.height) * STAMP_TEXT_SIZE / IMAGE_MAX_DIMENSION)
            val room = bitmap.width - 2 * STAMP_X
            val widest = lines.maxOf { paint.measureText(it) }
            if (room > 0 && widest > room) paint.textSize = maxOf(8f, paint.textSize * room / widest)
            val height = paint.measureText("yY")
            val cs = Canvas(bitmap)
            lines.forEachIndexed { i, line -> cs.drawText(line, STAMP_X, height * (i + 1) + STAMP_Y_OFFSET, paint) }
        } catch (e: Exception) {
            Log.e(TAG, e.message ?: "stamp failed")
        }
    }

    /** PhotoCaptureHelper.getAspectRatio: scales only when a side reaches maxSize. */
    fun getAspectRatio(width: Int, height: Int, maxSize: Int): String {
        return if (maxSize <= width || maxSize <= height) {
            val ratioX = maxSize.toFloat() / width.toFloat()
            val ratioY = maxSize.toFloat() / height.toFloat()
            val ratio = ratioX.coerceAtMost(ratioY)
            "${(width * ratio).toInt()},${(height * ratio).toInt()}"
        } else {
            "$width,$height"
        }
    }

    /** Utils.getBitmapString. */
    private fun getBitmapString(bitmap: Bitmap): String? {
        for (i in 0..1) {
            try {
                val stream = ByteArrayOutputStream()
                if (!bitmap.compress(Bitmap.CompressFormat.JPEG, PREVIEW_JPEG_QUALITY, stream)) continue
                val encoded = Base64.encodeToString(stream.toByteArray(), Base64.NO_WRAP)
                stream.close()
                return encoded
            } catch (e: Exception) {
                Log.d(TAG, "Exception in getBitmapString")
            } catch (e: OutOfMemoryError) {
                System.gc()
            }
        }
        return null
    }

    /** PhotoCaptureHelper.copyImage: filesDir/<UUID>.jpg (always ".jpg", the bitmap is written as JPEG). */
    private fun saveJpeg(context: Context, bitmap: Bitmap): String? {
        val file = File(context.filesDir, UUID.randomUUID().toString() + ".jpg")
        return try {
            val ok = FileOutputStream(file).use { fos ->
                val written = bitmap.compress(Bitmap.CompressFormat.JPEG, FILE_JPEG_QUALITY, fos)
                fos.flush()
                try {
                    fos.fd.sync()
                } catch (e: IOException) {
                    // written all the same
                }
                written
            }
            if (ok && file.length() > 0L) file.absolutePath else {
                file.delete()
                null
            }
        } catch (e: Exception) {
            Log.e(TAG, e.message ?: "saving the photo failed")
            file.delete()
            null
        }
    }
}
