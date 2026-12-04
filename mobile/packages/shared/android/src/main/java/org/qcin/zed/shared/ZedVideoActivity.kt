package org.qcin.zed.shared

import android.annotation.SuppressLint
import android.app.Activity
import android.graphics.Color
import android.net.Uri
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView

/**
 * 2026-12-04 (approved by the product owner): the requirement video of an NC, full screen inside the app. Never a download,
 * a share or a link out: YouTube through youtube-nocookie.com's embed player, a video file in an HTML5 player without its
 * download control, any other https page kept on its own site (links elsewhere are ignored) with downloads refused. The
 * page cannot open new windows; a long press does nothing. Closed with the Close button or Back.
 */
class ZedVideoActivity : Activity() {

    private var web: WebView? = null
    private var fullScreen: View? = null
    private var fullScreenCallback: WebChromeClient.CustomViewCallback? = null
    private lateinit var root: FrameLayout

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_FULLSCREEN or WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val kind = intent.getStringExtra(EXTRA_KIND) ?: ""
        val src = intent.getStringExtra(EXTRA_SRC) ?: ""
        val title = intent.getStringExtra(EXTRA_TITLE) ?: ""
        val html = pageFor(kind, src)
        if (html == null && !(kind == KIND_PAGE && isHttps(src))) {
            finish()
            return
        }

        root = FrameLayout(this).apply { setBackgroundColor(Color.BLACK) }
        val column = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        column.addView(topBar(title), LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))

        val view = WebView(this).apply {
            setBackgroundColor(Color.BLACK)
            settings.javaScriptEnabled = true
            settings.domStorageEnabled = true
            settings.mediaPlaybackRequiresUserGesture = false
            settings.allowFileAccess = false
            settings.allowContentAccess = false
            settings.setSupportMultipleWindows(false)
            settings.javaScriptCanOpenWindowsAutomatically = false
            settings.mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            isLongClickable = false
            setOnLongClickListener { true }
            // No download: whatever the page offers to save is ignored.
            setDownloadListener { _, _, _, _, _ -> }
            webViewClient = object : WebViewClient() {
                override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean =
                    !staysInside(kind, src, request.url)
            }
            webChromeClient = object : WebChromeClient() {
                override fun onShowCustomView(view: View, callback: CustomViewCallback) {
                    fullScreen?.let { root.removeView(it) }
                    fullScreen = view
                    fullScreenCallback = callback
                    root.addView(view, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
                }

                override fun onHideCustomView() = leaveFullScreen()
            }
        }
        web = view
        column.addView(view, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
        root.addView(column, FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
        setContentView(root)

        // YouTube's embed player needs an https referrer that names the app.
        if (html != null) view.loadDataWithBaseURL("https://$packageName/", html, "text/html", "utf-8", null)
        else view.loadUrl(src)
    }

    private fun topBar(title: String): View {
        val bar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = Gravity.CENTER_VERTICAL
            setBackgroundColor(Color.parseColor("#23656B"))
            val pad = dp(10)
            setPadding(pad, pad, pad, pad)
        }
        val heading = TextView(this).apply {
            text = title
            setTextColor(Color.WHITE)
            textSize = 15f
            // Long titles wrap; never cut.
            setSingleLine(false)
        }
        bar.addView(heading, LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f))
        val close = TextView(this).apply {
            text = "Close"
            setTextColor(Color.WHITE)
            textSize = 15f
            setPadding(dp(12), dp(6), dp(4), dp(6))
            isClickable = true
            contentDescription = "Close"
            setOnClickListener { finish() }
        }
        bar.addView(close, LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        return bar
    }

    private fun dp(value: Int) = (value * resources.displayMetrics.density).toInt()

    private fun leaveFullScreen() {
        fullScreen?.let { root.removeView(it) }
        fullScreen = null
        fullScreenCallback?.onCustomViewHidden()
        fullScreenCallback = null
    }

    @Deprecated("Back closes full screen first, then the player.")
    override fun onBackPressed() {
        if (fullScreen != null) leaveFullScreen()
        else {
            @Suppress("DEPRECATION")
            super.onBackPressed()
        }
    }

    override fun onPause() {
        web?.onPause()
        super.onPause()
    }

    override fun onResume() {
        super.onResume()
        web?.onResume()
    }

    override fun onDestroy() {
        web?.apply {
            stopLoading()
            loadUrl("about:blank")
            destroy()
        }
        web = null
        super.onDestroy()
    }

    companion object {
        const val EXTRA_KIND = "org.qcin.zed.shared.video.kind"
        const val EXTRA_SRC = "org.qcin.zed.shared.video.src"
        const val EXTRA_TITLE = "org.qcin.zed.shared.video.title"
        const val KIND_YOUTUBE = "youtube"
        const val KIND_FILE = "file"
        const val KIND_PAGE = "page"

        private val YOUTUBE_EMBED = Regex("^https://www\\.youtube-nocookie\\.com/embed/[A-Za-z0-9_-]{11}$")

        fun isHttps(src: String): Boolean =
            src.startsWith("https://", ignoreCase = true) && src.none { it.isWhitespace() || it == '"' || it == '<' || it == '>' || it == '\'' }

        fun isAllowed(kind: String, src: String): Boolean = when (kind) {
            KIND_YOUTUBE -> YOUTUBE_EMBED.matches(src)
            KIND_FILE, KIND_PAGE -> isHttps(src)
            else -> false
        }

        /** The player page for YouTube and video files; null for a page (opened itself) or an address that is not allowed. */
        fun pageFor(kind: String, src: String): String? {
            if (!isAllowed(kind, src)) return null
            val style = "<style>html,body{margin:0;height:100%;background:#000}iframe,video{position:fixed;inset:0;width:100%;height:100%;border:0}</style>"
            return when (kind) {
                KIND_YOUTUBE ->
                    "<!DOCTYPE html><html><head><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">$style</head><body>" +
                        "<iframe src=\"$src?rel=0&modestbranding=1&playsinline=1&autoplay=1\" allow=\"autoplay; encrypted-media; fullscreen\" " +
                        "referrerpolicy=\"strict-origin-when-cross-origin\" allowfullscreen></iframe></body></html>"
                KIND_FILE ->
                    "<!DOCTYPE html><html><head><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">$style</head><body>" +
                        "<video src=\"$src\" controls autoplay playsinline disablepictureinpicture controlslist=\"nodownload noremoteplayback\" " +
                        "oncontextmenu=\"return false\"></video></body></html>"
                else -> null
            }
        }

        /** A page kind stays on its own site; the YouTube player on YouTube's; a video file's page never navigates. */
        fun staysInside(kind: String, src: String, target: Uri?): Boolean {
            val url = target ?: return false
            val host = url.host?.lowercase() ?: return false
            if (url.scheme?.lowercase() != "https") return false
            return when (kind) {
                KIND_PAGE -> host == Uri.parse(src).host?.lowercase()
                KIND_YOUTUBE -> host == "www.youtube-nocookie.com" || host.endsWith(".youtube.com") || host.endsWith(".googlevideo.com")
                else -> false
            }
        }
    }
}
