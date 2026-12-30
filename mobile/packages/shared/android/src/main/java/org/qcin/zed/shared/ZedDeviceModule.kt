package org.qcin.zed.shared

import android.annotation.SuppressLint
import android.app.Activity
import android.app.ActivityManager
import android.app.DatePickerDialog
import android.app.TimePickerDialog
import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.location.LocationManager
import android.media.MediaMetadataRetriever
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.os.StatFs
import android.os.SystemClock
import android.provider.MediaStore
import android.provider.OpenableColumns
import android.provider.Settings
import android.speech.RecognizerIntent
import android.util.Base64
import android.widget.Toast
import androidx.core.content.FileProvider
import com.facebook.react.bridge.ActivityEventListener
import com.facebook.react.bridge.Arguments
import com.facebook.react.bridge.Promise
import com.facebook.react.bridge.ReactApplicationContext
import com.facebook.react.bridge.WritableMap
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.SecureRandom
import java.text.SimpleDateFormat
import java.util.TimeZone
import java.util.Calendar
import java.util.Date
import java.util.Locale
import java.util.UUID
import javax.crypto.SecretKeyFactory
import javax.crypto.spec.PBEKeySpec

/**
 * TurboModule "ZedDevice": the Android behaviour of the legacy apps that React Native does not provide one to one.
 * Method contracts are documented in src/native/NativeZedDevice.ts.
 */
class ZedDeviceModule(private val context: ReactApplicationContext) :
    NativeZedDeviceSpec(context), ActivityEventListener {

    private var pendingPromise: Promise? = null
    private var pendingRequest = 0
    private var captureUri: Uri? = null
    private var captureFile: File? = null
    private var videoFile: File? = null

    init {
        context.addActivityEventListener(this)
    }

    override fun getName() = NAME

    // ---- Device -------------------------------------------------------------------------------------------

    /** As the GeoStat apps' Utils.getDeviceInfo (DeviceInfo of the legacy request models). */
    @SuppressLint("HardwareIds")
    override fun getDeviceInfo(): WritableMap = Arguments.createMap().apply {
        putString("deviceId", Settings.Secure.getString(context.contentResolver, Settings.Secure.ANDROID_ID) ?: "")
        putString("osVersion", System.getProperty("os.version") + " (" + Build.VERSION.INCREMENTAL + ")")
        putInt("apiLevel", Build.VERSION.SDK_INT)
        putString("device", Build.DEVICE ?: "")
        putString("modelProduct", Build.MODEL + " (" + Build.PRODUCT + ")")
        putString("manufacturer", Build.MANUFACTURER ?: "")
    }

    override fun getAppInfo(): WritableMap {
        val info = context.packageManager.getPackageInfo(context.packageName, 0)
        @Suppress("DEPRECATION")
        val code = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) info.longVersionCode.toDouble() else info.versionCode.toDouble()
        return Arguments.createMap().apply {
            putString("packageName", context.packageName)
            putString("versionName", info.versionName ?: "")
            putDouble("versionCode", code)
            val resId = context.resources.getIdentifier("zed_environment", "string", context.packageName)
            putString("environment", if (resId != 0) context.getString(resId) else "production")
        }
    }

    /** LauncherActivity.checkAvailableRAM / checkAvailableMemory. */
    override fun getMemoryInfo(): WritableMap {
        val mi = ActivityManager.MemoryInfo()
        (context.getSystemService(Context.ACTIVITY_SERVICE) as ActivityManager).getMemoryInfo(mi)
        val stat = StatFs(Environment.getDataDirectory().path)
        return Arguments.createMap().apply {
            putDouble("availableRamMb", (mi.availMem / 1048576L).toDouble())
            putDouble("availableStorageMb", (stat.availableBlocksLong * stat.blockSizeLong / (1024L * 1024L)).toDouble())
        }
    }

    override fun isAutoTimeEnabled(): Boolean =
        Settings.Global.getInt(context.contentResolver, Settings.Global.AUTO_TIME, 0) == 1

    /** 2026-12-30: the phone's clock and, by its running time, the server's (phoneClock.ts). */
    override fun getClock(): WritableMap {
        val now = System.currentTimeMillis()
        return Arguments.createMap().apply {
            putBoolean("autoTime", isAutoTimeEnabled())
            putDouble("utcOffsetMinutes", (TimeZone.getDefault().getOffset(now) / 60000).toDouble())
            putDouble("now", now.toDouble())
            val offset = clockStore().takeIf { it.getInt(CLOCK_BOOT, -1) == bootCount() }?.getLong(CLOCK_OFFSET, 0L) ?: 0L
            putDouble("serverTime", if (offset == 0L) 0.0 else (offset + SystemClock.elapsedRealtime()).toDouble())
        }
    }

    /**
     * Keeps the server's time against the phone's running time until the phone is switched off (the boot count tells). The
     * latest time wins: an answer that waited on the way, or came from a store, says an earlier one.
     */
    override fun noteServerTime(serverMs: Double) {
        val offset = serverMs.toLong() - SystemClock.elapsedRealtime()
        val store = clockStore()
        val boot = bootCount()
        if (store.getInt(CLOCK_BOOT, -1) == boot && offset <= store.getLong(CLOCK_OFFSET, 0L)) return
        store.edit().putInt(CLOCK_BOOT, boot).putLong(CLOCK_OFFSET, offset).apply()
    }

    private fun clockStore() = context.getSharedPreferences("zed_clock", Context.MODE_PRIVATE)

    private fun bootCount(): Int = Settings.Global.getInt(context.contentResolver, Settings.Global.BOOT_COUNT, 0)

    override fun isGpsEnabled(): Boolean =
        (context.getSystemService(Context.LOCATION_SERVICE) as LocationManager).isProviderEnabled(LocationManager.GPS_PROVIDER)

    override fun openLocationSettings() {
        val activity = reactApplicationContext.getCurrentActivity()
        val intent = Intent(Settings.ACTION_LOCATION_SOURCE_SETTINGS)
        if (activity != null) activity.startActivity(intent)
        else context.startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    override fun getCurrentLocation(timeoutMs: Double, promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity()
        if (activity == null) {
            promise.reject(LocationFetcher.UNAVAILABLE, "No activity")
            return
        }
        LocationFetcher(activity, timeoutMs.toLong(), promise).start()
    }

    // ---- Camera, gallery, files ---------------------------------------------------------------------------

    /** BaseActivity.prepareCaptureImageIntent with Utils.createImageFile. */
    override fun capturePhoto(promise: Promise) = startCapture(promise, front = false)

    /** SelfieCapturingActivity.startCamera: the same capture, asking for the front camera when the phone has one. */
    override fun capturePhotoFront(promise: Promise) = startCapture(promise, front = true)

    private fun startCapture(promise: Promise, front: Boolean) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        if (!beginRequest(promise, REQUEST_CAPTURE)) return
        try {
            PhotoPipeline.deleteStaleFiles(context)
            val photoFile = PhotoPipeline.createImageFile(context)
            captureFile = photoFile
            captureUri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", photoFile)
            val intent = Intent(MediaStore.ACTION_IMAGE_CAPTURE).apply {
                putExtra(MediaStore.EXTRA_OUTPUT, captureUri)
                addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION or Intent.FLAG_GRANT_READ_URI_PERMISSION)
                if (front && context.packageManager.hasSystemFeature(PackageManager.FEATURE_CAMERA_FRONT)) {
                    putExtra("android.intent.extras.CAMERA_FACING", 1)
                    putExtra("android.intent.extras.LENS_FACING_FRONT", 1)
                    putExtra("android.intent.extra.USE_FRONT_CAMERA", true)
                }
            }
            activity.startActivityForResult(intent, REQUEST_CAPTURE)
        } catch (e: Exception) {
            finishRequest()?.reject("CAPTURE_FAILED", e.message, e)
        }
    }

    override fun pickImage(promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        if (!beginRequest(promise, REQUEST_PICK_IMAGE)) return
        try {
            try {
                activity.startActivityForResult(Intent(Intent.ACTION_PICK, MediaStore.Images.Media.EXTERNAL_CONTENT_URI), REQUEST_PICK_IMAGE)
            } catch (e: ActivityNotFoundException) {
                // 2026-12-04: phones without a gallery answering ACTION_PICK get the system's file chooser for images.
                val chooser = Intent(Intent.ACTION_GET_CONTENT).apply {
                    addCategory(Intent.CATEGORY_OPENABLE)
                    type = "image/*"
                }
                activity.startActivityForResult(chooser, REQUEST_PICK_IMAGE)
            }
        } catch (e: Exception) {
            finishRequest()?.reject("PICK_FAILED", e.message, e)
        }
    }

    override fun pickPdf(promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        if (!beginRequest(promise, REQUEST_PICK_PDF)) return
        try {
            val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).apply {
                addCategory(Intent.CATEGORY_OPENABLE)
                type = "application/pdf"
            }
            activity.startActivityForResult(intent, REQUEST_PICK_PDF)
        } catch (e: Exception) {
            finishRequest()?.reject("PICK_FAILED", e.message, e)
        }
    }

    override fun processImage(uri: String, latitude: String?, longitude: String?, promise: Promise) {
        Thread {
            try {
                val result = PhotoPipeline.process(context, Uri.parse(uri), latitude, longitude)
                if (result == null) {
                    promise.reject("PROCESS_FAILED", "Failed to save the captured photo, please try again")
                } else {
                    promise.resolve(Arguments.createMap().apply {
                        putString("photoPath", result.photoPath)
                        putString("base64", result.base64)
                        putString("timeStamp", result.timeStamp)
                        putInt("width", result.width)
                        putInt("height", result.height)
                    })
                }
            } catch (e: Throwable) {
                promise.reject("PROCESS_FAILED", e.message, e)
            }
        }.start()
    }

    override fun processImageInline(uri: String, latitude: String?, longitude: String?, promise: Promise) =
        processImageInlineQuality(uri, latitude, longitude, PhotoPipeline.PREVIEW_JPEG_QUALITY.toDouble(), promise)

    /** The consultant app's getBitmapString compressed at 100 instead of 75. */
    override fun processImageInlineQuality(uri: String, latitude: String?, longitude: String?, quality: Double, promise: Promise) {
        Thread {
            try {
                val result = PhotoPipeline.processInline(context, Uri.parse(uri), latitude, longitude, quality.toInt())
                if (result == null) {
                    promise.reject("PROCESS_FAILED", "Failed to process the captured photo, please try again")
                } else {
                    promise.resolve(Arguments.createMap().apply {
                        putString("base64", result.base64)
                        putString("timeStamp", result.timeStamp)
                        putInt("width", result.width)
                        putInt("height", result.height)
                    })
                }
            } catch (e: Throwable) {
                promise.reject("PROCESS_FAILED", e.message, e)
            }
        }.start()
    }

    /** 2026-12-30: the small grey picture realPicture.ts judges (is it the real thing or a picture of a screen). */
    override fun greyPicture(uri: String, maxSize: Double, detailSize: Double, promise: Promise) {
        Thread {
            try {
                val result = PhotoPipeline.grey(context, Uri.parse(uri), maxSize.toInt(), detailSize.toInt())
                if (result == null) {
                    promise.reject("PROCESS_FAILED", "Failed to process the captured photo, please try again")
                } else {
                    promise.resolve(Arguments.createMap().apply {
                        putInt("width", result.width)
                        putInt("height", result.height)
                        putString("grey", Base64.encodeToString(result.grey, Base64.NO_WRAP))
                        putString("detail", Base64.encodeToString(result.detail, Base64.NO_WRAP))
                        putInt("detailSize", result.detailSize)
                        putInt("focal35", result.focal35)
                    })
                }
            } catch (e: Throwable) {
                promise.reject("PROCESS_FAILED", e.message, e)
            }
        }.start()
    }

    /** PhotosHelper.copyPdf. */
    // ---- Video (2026-12-01, the consultant app's Owner Video Byte) ------------------------------------------------

    /** filesDir/OwnerVideos: the recorded or picked videos, shared with the phone's player through the FileProvider. */
    private fun videoDir(): File = File(context.filesDir, VIDEO_FOLDER).apply { if (!exists()) mkdirs() }

    override fun captureVideo(maxSeconds: Double, promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        if (!beginRequest(promise, REQUEST_CAPTURE_VIDEO)) return
        try {
            val file = File(videoDir(), UUID.randomUUID().toString() + ".mp4")
            videoFile = file
            val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file)
            val intent = Intent(MediaStore.ACTION_VIDEO_CAPTURE).apply {
                putExtra(MediaStore.EXTRA_OUTPUT, uri)
                // The camera stops the recording by itself at the limit.
                putExtra(MediaStore.EXTRA_DURATION_LIMIT, maxSeconds.toInt())
                putExtra(MediaStore.EXTRA_VIDEO_QUALITY, 1)
                addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION or Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            activity.startActivityForResult(intent, REQUEST_CAPTURE_VIDEO)
        } catch (e: Exception) {
            videoFile?.delete()
            finishRequest()?.reject("CAPTURE_FAILED", e.message, e)
        }
    }

    override fun pickVideo(promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        if (!beginRequest(promise, REQUEST_PICK_VIDEO)) return
        try {
            activity.startActivityForResult(Intent(Intent.ACTION_PICK, MediaStore.Video.Media.EXTERNAL_CONTENT_URI).setType("video/*"), REQUEST_PICK_VIDEO)
        } catch (e: Exception) {
            finishRequest()?.reject("PICK_FAILED", e.message, e)
        }
    }

    override fun openVideo(path: String) {
        val file = File(path)
        if (file.parentFile?.canonicalPath != videoDir().canonicalPath) {
            Toast.makeText(context, "Video not found", Toast.LENGTH_SHORT).show()
            return
        }
        startViewer(file, "video/mp4")
    }

    /** The recording (or a copy of the content the camera or gallery answered) described for the screen. */
    private fun finishVideo(promise: Promise, file: File, source: Uri?) {
        Thread {
            try {
                if ((!file.exists() || file.length() == 0L) && source != null) {
                    val input = context.contentResolver.openInputStream(source) ?: throw IOException("Unable to read the video")
                    file.createNewFile()
                    input.use { writeStreamToFile(it, file) }
                }
                if (!file.exists() || file.length() == 0L) {
                    file.delete()
                    promise.resolve(null)
                    return@Thread
                }
                promise.resolve(describeVideo(file))
            } catch (e: Exception) {
                file.delete()
                promise.reject("VIDEO_FAILED", e.message, e)
            }
        }.start()
    }

    private fun describeVideo(file: File): WritableMap {
        val retriever = MediaMetadataRetriever()
        try {
            retriever.setDataSource(file.absolutePath)
            val duration = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
            val mime = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_MIMETYPE) ?: ""
            var thumbnail = ""
            retriever.getFrameAtTime(500_000L, MediaMetadataRetriever.OPTION_CLOSEST_SYNC)?.let { frame ->
                val width = 480
                val scaled = if (frame.width > width) Bitmap.createScaledBitmap(frame, width, frame.height * width / frame.width, true) else frame
                val out = java.io.ByteArrayOutputStream()
                scaled.compress(Bitmap.CompressFormat.JPEG, 70, out)
                thumbnail = android.util.Base64.encodeToString(out.toByteArray(), android.util.Base64.NO_WRAP)
            }
            return Arguments.createMap().apply {
                putString("path", file.absolutePath)
                putDouble("durationMs", duration.toDouble())
                putDouble("size", file.length().toDouble())
                putString("mimeType", mime)
                putString("thumbnail", thumbnail)
            }
        } finally {
            try { retriever.release() } catch (_: Exception) {}
        }
    }

    override fun copyPdf(uri: String, promise: Promise) {
        Thread {
            try {
                val input = context.contentResolver.openInputStream(Uri.parse(uri))
                if (input == null) {
                    promise.reject("COPY_FAILED", "Unable to read the file")
                } else {
                    val file = File(context.filesDir, UUID.randomUUID().toString() + ".pdf")
                    file.createNewFile()
                    input.use { writeStreamToFile(it, file) }
                    promise.resolve(file.absolutePath)
                }
            } catch (e: Exception) {
                promise.reject("COPY_FAILED", e.message, e)
            }
        }.start()
    }

    override fun readFileBase64(path: String, promise: Promise) {
        Thread {
            try {
                promise.resolve(android.util.Base64.encodeToString(File(path).readBytes(), android.util.Base64.NO_WRAP))
            } catch (e: Exception) {
                promise.reject("READ_FAILED", e.message, e)
            }
        }.start()
    }

    /** Utils.deletePhoto. */
    override fun deleteFile(path: String): Boolean = try {
        val f = File(path)
        f.exists() && f.delete()
    } catch (e: Exception) {
        false
    }

    override fun fileExists(path: String): Boolean = File(path).exists()

    /** PhotoCaptureHelper.viewImage. */
    override fun openImage(path: String) {
        val target = File(PhotoPipeline.sharedCacheDir(context), "Image.jpg")
        target.createNewFile()
        FileInputStream(File(path)).use { writeStreamToFile(it, target) }
        startViewer(target, "image/*")
    }

    /** PhotosHelper.setPdfViewListener / Utils.openPdf. */
    override fun openPdf(path: String, fileName: String) {
        val target = File(PhotoPipeline.sharedCacheDir(context), fileName)
        target.createNewFile()
        FileInputStream(File(path)).use { writeStreamToFile(it, target) }
        startViewer(target, "application/pdf")
    }

    /** 2026-12-04: a downloaded suggested template (Word, Excel ...) opened in an app for its type. */
    override fun openFile(path: String, fileName: String, mimeType: String) {
        val safeName = fileName.replace(Regex("[^A-Za-z0-9._-]"), "_").ifEmpty { "file" }
        val target = File(PhotoPipeline.sharedCacheDir(context), safeName)
        target.createNewFile()
        FileInputStream(File(path)).use { writeStreamToFile(it, target) }
        startViewer(target, mimeType.ifBlank { "application/octet-stream" })
    }

    /** 2026-12-04: the NC requirement video, full screen inside the app (ZedVideoActivity: no download, share or link out). */
    override fun playVideo(kind: String, src: String, title: String) {
        if (!ZedVideoActivity.isAllowed(kind, src)) {
            Toast.makeText(context, "The video could not be played.", Toast.LENGTH_SHORT).show()
            return
        }
        val intent = Intent(context, ZedVideoActivity::class.java).apply {
            putExtra(ZedVideoActivity.EXTRA_KIND, kind)
            putExtra(ZedVideoActivity.EXTRA_SRC, src)
            putExtra(ZedVideoActivity.EXTRA_TITLE, title)
        }
        val activity = reactApplicationContext.getCurrentActivity()
        if (activity != null) activity.startActivity(intent)
        else context.startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
    }

    private fun startViewer(file: File, mime: String) {
        try {
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", file), mime)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            val activity = reactApplicationContext.getCurrentActivity()
            if (activity != null) activity.startActivity(intent)
            else context.startActivity(intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        } catch (e: ActivityNotFoundException) {
            Toast.makeText(context, "No suitable application found to perform this action", Toast.LENGTH_SHORT).show()
        }
    }

    // ---- Misc ----------------------------------------------------------------------------------------------

    override fun pickDate(initial: String?, promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        val c = Calendar.getInstance()
        initial?.let { runCatching { SimpleDateFormat("yyyy-MM-dd", Locale.ENGLISH).parse(it) }.getOrNull() }?.let { c.time = it }
        activity.runOnUiThread {
            var settled = false
            val dialog = DatePickerDialog(activity, { _, y, m, d ->
                settled = true
                promise.resolve(String.format(Locale.ENGLISH, "%04d-%02d-%02d", y, m + 1, d))
            }, c.get(Calendar.YEAR), c.get(Calendar.MONTH), c.get(Calendar.DAY_OF_MONTH))
            dialog.setOnDismissListener { if (!settled) { settled = true; promise.resolve(null) } }
            dialog.show()
        }
    }

    /** DatePickerFragment with allowOnlyFuture / allowOnlyPast: limits in epoch milliseconds, negative for none. */
    override fun pickDateInRange(initial: String?, minMillis: Double, maxMillis: Double, promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        val c = Calendar.getInstance()
        initial?.let { runCatching { SimpleDateFormat("yyyy-MM-dd", Locale.ENGLISH).parse(it) }.getOrNull() }?.let { c.time = it }
        activity.runOnUiThread {
            var settled = false
            val dialog = DatePickerDialog(activity, { _, y, m, d ->
                settled = true
                promise.resolve(String.format(Locale.ENGLISH, "%04d-%02d-%02d", y, m + 1, d))
            }, c.get(Calendar.YEAR), c.get(Calendar.MONTH), c.get(Calendar.DAY_OF_MONTH))
            if (minMillis >= 0) dialog.datePicker.minDate = minMillis.toLong()
            if (maxMillis >= 0) dialog.datePicker.maxDate = maxMillis.toLong()
            dialog.setOnDismissListener { if (!settled) { settled = true; promise.resolve(null) } }
            dialog.show()
        }
    }

    /**
     * TimePickerFragment (12-hour dialog at the given time, or now) and TimeInputHelper.setTime: the time in the
     * device's own format (DateFormat.getTimeFormat). Resolves {text, hour, minute}, or null when cancelled.
     */
    override fun pickTime(hour: Double, minute: Double, promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        val now = Calendar.getInstance()
        val h = if (hour >= 0) hour.toInt() else now.get(Calendar.HOUR_OF_DAY)
        val m = if (minute >= 0) minute.toInt() else now.get(Calendar.MINUTE)
        activity.runOnUiThread {
            var settled = false
            val dialog = TimePickerDialog(activity, { _, hourOfDay, min ->
                settled = true
                val c = Calendar.getInstance().apply {
                    set(Calendar.HOUR_OF_DAY, hourOfDay)
                    set(Calendar.MINUTE, min)
                    set(Calendar.SECOND, 0)
                    set(Calendar.MILLISECOND, 0)
                }
                promise.resolve(Arguments.createMap().apply {
                    putString("text", android.text.format.DateFormat.getTimeFormat(activity).format(c.time))
                    putInt("hour", hourOfDay)
                    putInt("minute", min)
                })
            }, h, m, false)
            dialog.setOnDismissListener { if (!settled) { settled = true; promise.resolve(null) } }
            dialog.show()
        }
    }

    /**
     * MobileApiWebService.getPhoto: downloads to cacheDir/downloads/<fileName> and resolves the path. New in V4: the
     * app sign-in token travels in the X-Zed-App-Token header, as on the other calls.
     */
    override fun downloadFile(url: String, fileName: String, appToken: String?, promise: Promise) {
        Thread {
            var connection: HttpURLConnection? = null
            try {
                connection = (URL(url).openConnection() as HttpURLConnection).apply {
                    connectTimeout = 60_000
                    readTimeout = 60_000
                    if (!appToken.isNullOrEmpty()) setRequestProperty(APP_TOKEN_HEADER, appToken)
                }
                if (connection.responseCode !in 200..299) {
                    promise.reject("DOWNLOAD_FAILED", "HTTP " + connection.responseCode)
                    return@Thread
                }
                val dir = File(context.cacheDir, "downloads").apply { mkdirs() }
                // 2026-12-19 (security audit L-13): earlier downloads (unit documents, reports) are not kept on the phone.
                pruneDownloads(dir)
                val safeName = fileName.replace(Regex("[^A-Za-z0-9._-]"), "_").ifEmpty { "file" }
                val file = File(dir, safeName)
                connection.inputStream.use { writeStreamToFile(it, file) }
                promise.resolve(file.absolutePath)
            } catch (e: Exception) {
                promise.reject("DOWNLOAD_FAILED", e.message, e)
            } finally {
                connection?.disconnect()
            }
        }.start()
    }

    /** Deletes the downloads older than a day (one being viewed now is newer); a file that cannot be deleted stays. */
    private fun pruneDownloads(dir: File) {
        val before = System.currentTimeMillis() - 24L * 60 * 60 * 1000
        dir.listFiles()?.forEach { f -> if (f.isFile && f.lastModified() < before) runCatching { f.delete() } }
    }

    // ---- Voice typing (2026-11-21) ----------------------------------------------------------------------------

    private fun speechIntent(language: String?, prompt: String?) = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH).apply {
        putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
        putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 1)
        if (!language.isNullOrBlank()) {
            putExtra(RecognizerIntent.EXTRA_LANGUAGE, language)
            putExtra(RecognizerIntent.EXTRA_LANGUAGE_PREFERENCE, language)
        }
        if (!prompt.isNullOrBlank()) putExtra(RecognizerIntent.EXTRA_PROMPT, prompt)
    }

    /** The phone's speech service handles the microphone (and its permission), so the app asks for none. */
    override fun isSpeechAvailable(): Boolean = try {
        speechIntent(null, null).resolveActivity(context.packageManager) != null
    } catch (e: Exception) {
        false
    }

    override fun recognizeSpeech(language: String, prompt: String?, promise: Promise) {
        val activity = reactApplicationContext.getCurrentActivity() ?: return promise.reject("NO_ACTIVITY", "No activity")
        if (!beginRequest(promise, REQUEST_SPEECH)) return
        try {
            activity.startActivityForResult(speechIntent(language, prompt), REQUEST_SPEECH)
        } catch (e: ActivityNotFoundException) {
            finishRequest()?.reject("SPEECH_UNAVAILABLE", e.message, e)
        } catch (e: Exception) {
            finishRequest()?.reject("SPEECH_FAILED", e.message, e)
        }
    }

    override fun setClipboard(text: String) {
        val clipboard = context.getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        clipboard.setPrimaryClip(ClipData.newPlainText("ZED ID", text))
    }

    override fun hashPassword(password: String, saltHex: String, iterations: Double): String {
        val spec = PBEKeySpec(password.toCharArray(), hexToBytes(saltHex), iterations.toInt(), 256)
        val bytes = SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(spec).encoded
        return bytesToHex(bytes)
    }

    override fun randomHex(bytes: Double): String {
        val b = ByteArray(bytes.toInt())
        SecureRandom().nextBytes(b)
        return bytesToHex(b)
    }

    /**
     * Any stored type as text (the legacy apps also kept booleans, e.g. SiteTourStatus). New in V4: strings are kept
     * encrypted (SecureStore); a plain legacy string is read as it is. A value that cannot be decrypted reads as unset.
     */
    override fun getPreference(file: String, key: String): String? =
        when (val v = context.getSharedPreferences(file, Context.MODE_PRIVATE).all[key]) {
            null -> null
            is String -> SecureStore.reveal(v)
            else -> v.toString()
        }

    override fun setPreferenceBoolean(file: String, key: String, value: Boolean) {
        context.getSharedPreferences(file, Context.MODE_PRIVATE).edit().putBoolean(key, value).apply()
    }

    override fun setPreference(file: String, key: String, value: String) {
        context.getSharedPreferences(file, Context.MODE_PRIVATE).edit().putString(key, SecureStore.encrypt(value)).apply()
    }

    override fun removePreference(file: String, key: String) {
        context.getSharedPreferences(file, Context.MODE_PRIVATE).edit().remove(key).apply()
    }

    /** Encrypts the plain string values a legacy app (or an earlier build) left in this file. */
    override fun protectPreferences(file: String) {
        val prefs = context.getSharedPreferences(file, Context.MODE_PRIVATE)
        val plain = prefs.all.filter { (_, v) -> v is String && !SecureStore.isEncrypted(v) }
        if (plain.isEmpty()) return
        val editor = prefs.edit()
        for ((k, v) in plain) editor.putString(k, SecureStore.encrypt(v as String))
        editor.commit()
    }

    // ---- Encrypted databases (src/db/encryptedDatabase.ts) -------------------------------------------------

    override fun getDatabaseKey(): String = SecureStore.databaseKey(context)

    override fun getDatabaseFileState(name: String): String = DatabaseFiles.state(context, name)

    override fun getDatabasePath(name: String): String = DatabaseFiles.path(context, name).absolutePath

    override fun deleteTempDatabase(name: String) = DatabaseFiles.deleteTemp(context, name)

    override fun replaceDatabaseWithEncrypted(name: String, tempName: String) =
        DatabaseFiles.replaceWithEncrypted(context, name, tempName)

    override fun moveDatabaseAside(name: String, reason: String): String = DatabaseFiles.moveAside(context, name, reason)

    // ---- Activity results -----------------------------------------------------------------------------------

    private fun beginRequest(promise: Promise, request: Int): Boolean {
        if (pendingPromise != null) {
            promise.reject("BUSY", "Another request is in progress")
            return false
        }
        pendingPromise = promise
        pendingRequest = request
        return true
    }

    private fun finishRequest(): Promise? {
        val p = pendingPromise
        pendingPromise = null
        pendingRequest = 0
        return p
    }

    override fun onActivityResult(activity: Activity, requestCode: Int, resultCode: Int, data: Intent?) {
        if (requestCode != pendingRequest) return
        val promise = finishRequest() ?: return
        if (resultCode != Activity.RESULT_OK) {
            if (requestCode == REQUEST_CAPTURE) captureFile?.delete()
            if (requestCode == REQUEST_CAPTURE_VIDEO) videoFile?.delete()
            promise.resolve(null)
            return
        }
        when (requestCode) {
            REQUEST_CAPTURE_VIDEO -> {
                val file = videoFile ?: return promise.resolve(null)
                finishVideo(promise, file, data?.data)
            }
            REQUEST_PICK_VIDEO -> {
                val uri = data?.data ?: return promise.resolve(null)
                finishVideo(promise, File(videoDir(), UUID.randomUUID().toString() + ".mp4"), uri)
            }
            REQUEST_CAPTURE -> finishCapture(promise, captureFile, captureUri, data?.data)
            REQUEST_SPEECH -> {
                val heard = data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull { it.isNotBlank() }
                promise.resolve(heard)
            }
            else -> {
                val uri = data?.data
                if (uri == null) {
                    promise.resolve(null)
                } else {
                    promise.resolve(Arguments.createMap().apply {
                        putString("uri", uri.toString())
                        putDouble("size", querySize(uri).toDouble())
                    })
                }
            }
        }
    }

    /**
     * The camera's answer. Fixed 2026-12-04: the file the camera was asked to write (EXTRA_OUTPUT) wins when it holds the
     * photo; some cameras also return an unrelated uri in the result, which the legacy code preferred. Some cameras answer
     * before the file is written: it is awaited for up to two seconds. RESULT_OK with no photo at all (an empty file and
     * no uri) rejects CAPTURE_EMPTY instead of handing the screen an empty image that then "goes missing".
     */
    private fun finishCapture(promise: Promise, file: File?, fileUri: Uri?, resultUri: Uri?) {
        Thread {
            try {
                var waited = 0L
                while (file != null && resultUri == null && file.length() == 0L && waited < CAPTURE_WAIT_MS) {
                    Thread.sleep(100L)
                    waited += 100L
                }
                val uri = when {
                    file != null && file.length() > 0L -> fileUri ?: Uri.fromFile(file)
                    else -> resultUri
                }
                if (uri == null) {
                    file?.delete()
                    promise.reject("CAPTURE_EMPTY", "The camera returned no photo, please try again")
                } else {
                    promise.resolve(Arguments.createMap().apply {
                        putString("uri", uri.toString())
                        putString("tempPath", file?.absolutePath ?: "")
                    })
                }
            } catch (e: Exception) {
                promise.reject("CAPTURE_FAILED", e.message, e)
            }
        }.start()
    }

    override fun onNewIntent(intent: Intent) {}

    /** PhotosHelper.addPhoto size check (OpenableColumns.SIZE). */
    private fun querySize(uri: Uri): Long = try {
        context.contentResolver.query(uri, null, null, null, null)?.use { c ->
            val idx = c.getColumnIndex(OpenableColumns.SIZE)
            if (idx >= 0 && c.moveToFirst()) c.getLong(idx) else -1L
        } ?: -1L
    } catch (e: Exception) {
        -1L
    }

    companion object {
        const val NAME = "ZedDevice"
        const val APP_TOKEN_HEADER = "X-Zed-App-Token"
        private const val REQUEST_CAPTURE = 9100
        private const val REQUEST_PICK_IMAGE = 9101
        private const val REQUEST_PICK_PDF = 9102
        private const val REQUEST_SPEECH = 9103
        private const val REQUEST_CAPTURE_VIDEO = 9104
        private const val REQUEST_PICK_VIDEO = 9105
        private const val VIDEO_FOLDER = "OwnerVideos"
        private const val CAPTURE_WAIT_MS = 2000L

        /** The server's time against the phone's running time, and the boot it was noted in (noteServerTime). */
        private const val CLOCK_BOOT = "boot"
        private const val CLOCK_OFFSET = "offset"

        /** Utils.writeStreamToFile. */
        fun writeStreamToFile(stream: InputStream, file: File) {
            try {
                FileOutputStream(file).use { out ->
                    val buffer = ByteArray(10 * 1024)
                    var length: Int
                    while (stream.read(buffer).also { length = it } != -1) {
                        out.write(buffer, 0, length)
                    }
                }
            } catch (e: IOException) {
                e.printStackTrace()
            }
        }

        fun bytesToHex(bytes: ByteArray): String = bytes.joinToString("") { "%02x".format(it) }

        fun hexToBytes(hex: String): ByteArray =
            ByteArray(hex.length / 2) { i -> hex.substring(i * 2, i * 2 + 2).toInt(16).toByte() }

        @Suppress("unused")
        fun now(pattern: String): String = SimpleDateFormat(pattern, Locale.ENGLISH).format(Date())
    }
}
