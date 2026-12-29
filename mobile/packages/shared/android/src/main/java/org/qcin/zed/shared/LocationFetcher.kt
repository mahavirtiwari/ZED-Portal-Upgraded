package org.qcin.zed.shared

import android.annotation.SuppressLint
import android.app.Activity
import android.content.Context
import android.location.Location
import android.location.LocationManager
import android.os.Build
import android.os.Looper
import android.os.SystemClock
import com.facebook.react.bridge.Arguments
import com.facebook.react.bridge.Promise
import com.google.android.gms.location.FusedLocationProviderClient
import com.google.android.gms.location.LocationCallback
import com.google.android.gms.location.LocationRequest
import com.google.android.gms.location.LocationResult
import com.google.android.gms.location.LocationServices
import com.google.android.gms.location.Priority
import java.util.Timer
import java.util.TimerTask
import kotlin.math.abs

/**
 * The legacy global/LocationFetcher.java: fused provider, last known location first, then high-accuracy updates
 * (interval 1 s, fastest 0.5 s). A fix counts when it is not mocked, accuracy <= 100 m and younger than 15 minutes.
 * On timeout (10 s in the legacy apps) the last non-mocked location younger than 15 minutes is used whatever its accuracy.
 *
 * 2026-12-30 (the user: the apps must be fake GPS and fake time proof):
 * - one mocked location in an update refuses the request (it took all of them), as does a mocked position of the last two
 *   minutes at the phone's own GPS or network provider, and a mocked last location when no real fix comes;
 * - a location's age is measured by the phone's running time, not its clock, and an old one is no longer used (it was taken
 *   whatever its age, so a picture could carry the place of hours before);
 * - a satellite fix carries the true time: more than ten minutes from the phone's clock refuses the request (CLOCK).
 */
class LocationFetcher(
    private val activity: Activity,
    private val timeoutMs: Long,
    private val promise: Promise,
) {
    private var lastLocation: Location? = null
    private var currentLocation: Location? = null
    private lateinit var client: FusedLocationProviderClient
    private val timer = Timer()
    private var resultReturned = false
    private var mockSeen = false

    private val callback = object : LocationCallback() {
        override fun onLocationResult(locationResult: LocationResult) {
            if (locationResult.locations.any { isMock(it) }) {
                returnResult(MOCKED_MESSAGE)
                return
            }
            for (location in locationResult.locations) {
                if (ageMs(location) >= LOCATION_THRESHOLD) continue
                lastLocation = location
                if (location.accuracy <= 100) currentLocation = location
            }
            if (currentLocation != null) returnResult(null)
        }
    }

    @SuppressLint("MissingPermission")
    fun start() {
        try {
            client = LocationServices.getFusedLocationProviderClient(activity)
            if (providerMocked()) {
                returnResult(MOCKED_MESSAGE)
                return
            }
            client.lastLocation.addOnSuccessListener { location ->
                if (location != null && isMock(location)) mockSeen = true
                else if (location != null && ageMs(location) < LOCATION_THRESHOLD) {
                    if (lastLocation == null) lastLocation = location
                    if (currentLocation == null && location.accuracy <= 100) currentLocation = location
                }
            }
            val request = LocationRequest.Builder(Priority.PRIORITY_HIGH_ACCURACY, 1000)
                .setMinUpdateIntervalMillis(500)
                .build()
            client.requestLocationUpdates(request, callback, Looper.getMainLooper())
            timer.schedule(object : TimerTask() {
                override fun run() {
                    activity.runOnUiThread { onRequestTimeout(null) }
                }
            }, timeoutMs)
        } catch (e: SecurityException) {
            resultReturned = true
            promise.reject(NO_PERMISSION, "Location permission needed to access current location", e)
        } catch (e: Exception) {
            resultReturned = true
            promise.reject(UNAVAILABLE, e.message, e)
        }
    }

    private fun returnResult(errorMessage: String?) {
        onRequestTimeout(errorMessage)
        timer.cancel()
        timer.purge()
    }

    private fun onRequestTimeout(errorMessage: String?) {
        if (resultReturned) return
        if (!errorMessage.isNullOrEmpty()) {
            promise.reject(MOCKED, errorMessage)
        } else {
            if (currentLocation == null) currentLocation = lastLocation
            val location = currentLocation
            if (location != null && clockWrong(location)) {
                promise.reject(CLOCK, "The phone's time is not the satellites' time")
            } else if (location != null) {
                promise.resolve(Arguments.createMap().apply {
                    putDouble("latitude", location.latitude)
                    putDouble("longitude", location.longitude)
                    // Kotlin Double.toString, as the legacy location.latitude.toString()
                    putString("latitudeText", location.latitude.toString())
                    putString("longitudeText", location.longitude.toString())
                    putDouble("accuracy", location.accuracy.toDouble())
                    putDouble("time", location.time.toDouble())
                })
            } else if (mockSeen) {
                promise.reject(MOCKED, MOCKED_MESSAGE)
            } else {
                promise.reject(UNAVAILABLE, "Location unavailable")
            }
        }
        try {
            client.removeLocationUpdates(callback)
        } catch (_: Exception) {
        }
        resultReturned = true
    }

    private fun isMock(location: Location): Boolean =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) location.isMock
        else @Suppress("DEPRECATION") location.isFromMockProvider

    /** The age of a fix by the time the phone has been running, which the date and time settings do not change. */
    private fun ageMs(location: Location): Long =
        (SystemClock.elapsedRealtimeNanos() - location.elapsedRealtimeNanos) / 1_000_000L

    /** A mock app feeding the phone's own providers in the last two minutes. */
    @SuppressLint("MissingPermission")
    private fun providerMocked(): Boolean = try {
        val manager = activity.getSystemService(Context.LOCATION_SERVICE) as LocationManager
        listOf(LocationManager.GPS_PROVIDER, LocationManager.NETWORK_PROVIDER)
            .mapNotNull { manager.getLastKnownLocation(it) }
            .any { isMock(it) && ageMs(it) < MOCK_RECENT }
    } catch (_: Exception) {
        false
    }

    /** More than a month apart is a phone whose satellite chip counts its weeks wrongly, not a changed clock. */
    private fun clockWrong(location: Location): Boolean {
        val difference = abs(System.currentTimeMillis() - ageMs(location) - location.time)
        return difference > CLOCK_LIMIT && difference < CLOCK_IGNORE
    }

    companion object {
        const val MOCK_RECENT = 2 * 60 * 1000L
        const val CLOCK_LIMIT = 10 * 60 * 1000L
        const val CLOCK_IGNORE = 31 * 24 * 60 * 60 * 1000L
        const val CLOCK = "CLOCK"
        const val LOCATION_THRESHOLD = 15 * 60 * 1000L
        const val MOCKED = "MOCKED"
        const val UNAVAILABLE = "UNAVAILABLE"
        const val NO_PERMISSION = "NO_PERMISSION"
        const val MOCKED_MESSAGE = "Seems like the location is mocked, please uninstall any mock GPS apps and try again"
    }
}
