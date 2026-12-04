package org.punnya.attendance.service;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.location.Location;
import android.location.LocationListener;
import android.location.LocationManager;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.net.wifi.WifiInfo;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;

import androidx.annotation.NonNull;
import androidx.core.content.ContextCompat;
import androidx.core.location.LocationManagerCompat;

public class WifiAndLocationDetector {

    public interface DetectionListener {
        void onWifiStatusChanged(String ssid, String bssid, boolean isOfficeWifi, boolean needsLocationForSsid);
        void onLocationUpdated(Location location, double distanceMeters, boolean insideGeofence, boolean isMockDetected);
        void onOfficeWifiAutoClockInTriggered(String ssid);
    }

    private final Context context;
    private final PreferencesManager prefs;
    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private DetectionListener listener;
    private ConnectivityManager.NetworkCallback networkCallback;
    private LocationManager locationManager;
    private LocationListener locationListener;

    private String currentSsid = "Not Connected";
    private String currentBssid = "";
    private boolean officeWifiConnected = false;
    private boolean insideGeofence = false;
    private boolean mockDetected = false;
    private double lastDistanceMeters = Double.MAX_VALUE;
    private Location lastValidLocation;

    public WifiAndLocationDetector(Context context, PreferencesManager prefs) {
        this.context = context.getApplicationContext();
        this.prefs = prefs;
    }

    public void setListener(DetectionListener listener) {
        this.listener = listener;
    }

    public void startMonitoring() {
        stopMonitoring();
        startWifiMonitoring();
        startLocationUpdates();
        checkCurrentStatus();
    }

    public void stopMonitoring() {
        stopWifiMonitoring();
        stopLocationUpdates();
    }

    public String getCurrentWifiSSID() {
        return currentSsid;
    }

    public String getCurrentWifiBSSID() {
        return currentBssid;
    }

    public boolean isOfficeWifiConnected() {
        return officeWifiConnected;
    }

    public boolean isInsideOfficeGeofence() {
        return insideGeofence;
    }

    public boolean isMockLocationDetected() {
        return mockDetected;
    }

    public double getLastDistanceMeters() {
        return lastDistanceMeters;
    }

    public Location getLastValidLocation() {
        return lastValidLocation;
    }

    public boolean hasLocationPermission() {
        return ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED
            || ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_COARSE_LOCATION) == PackageManager.PERMISSION_GRANTED;
    }

    public boolean isLocationServiceEnabled() {
        try {
            LocationManager lm = (LocationManager) context.getSystemService(Context.LOCATION_SERVICE);
            return lm != null && LocationManagerCompat.isLocationEnabled(lm);
        } catch (Exception e) {
            return false;
        }
    }

    public void checkCurrentStatus() {
        evaluateWifiState(null);

        Location loc = getLastKnownLocation();
        if (loc != null) {
            evaluateLocation(loc);
        }
    }

    private void evaluateWifiState(WifiInfo callbackWifiInfo) {
        String ssid = "Not Connected";
        String bssid = "";
        boolean onWifiTransport = false;

        try {
            ConnectivityManager cm = (ConnectivityManager) context.getSystemService(Context.CONNECTIVITY_SERVICE);
            if (cm != null) {
                Network activeNet = cm.getActiveNetwork();
                if (activeNet != null) {
                    NetworkCapabilities caps = cm.getNetworkCapabilities(activeNet);
                    if (caps != null && caps.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)) {
                        onWifiTransport = true;
                        WifiInfo info = callbackWifiInfo;
                        if (info == null && Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q && caps.getTransportInfo() instanceof WifiInfo) {
                            info = (WifiInfo) caps.getTransportInfo();
                        }
                        if (info == null) {
                            WifiManager wm = (WifiManager) context.getSystemService(Context.WIFI_SERVICE);
                            if (wm != null) {
                                info = wm.getConnectionInfo();
                            }
                        }
                        if (info != null) {
                            String rawSsid = info.getSSID();
                            if (rawSsid != null) {
                                rawSsid = rawSsid.trim();
                                if (rawSsid.startsWith("\"") && rawSsid.endsWith("\"") && rawSsid.length() >= 2) {
                                    rawSsid = rawSsid.substring(1, rawSsid.length() - 1);
                                }
                                if (!rawSsid.isEmpty() && !"<unknown ssid>".equalsIgnoreCase(rawSsid)) {
                                    ssid = rawSsid;
                                } else {
                                    ssid = "Wi-Fi Connected";
                                }
                            }
                            if (info.getBSSID() != null && !"02:00:00:00:00:00".equals(info.getBSSID())) {
                                bssid = info.getBSSID();
                            }
                        } else {
                            ssid = "Wi-Fi Connected";
                        }
                    }
                }
            }
        } catch (Exception ignored) { }

        boolean needsLocation = onWifiTransport && "Wi-Fi Connected".equals(ssid) && (!hasLocationPermission() || !isLocationServiceEnabled());
        boolean isOffice = isOfficeWifi(ssid);

        currentSsid = ssid;
        currentBssid = bssid;
        officeWifiConnected = isOffice;

        if (listener != null) {
            listener.onWifiStatusChanged(ssid, bssid, isOffice, needsLocation);
        }
    }

    public boolean isOfficeWifi(String ssid) {
        if (ssid == null || ssid.isEmpty()
            || "Not Connected".equalsIgnoreCase(ssid)
            || "Disconnected".equalsIgnoreCase(ssid)
            || "Wi-Fi Connected".equalsIgnoreCase(ssid)) {
            return false;
        }

        String allowed = prefs.getOfficeWifiSsids();
        if (allowed == null || allowed.isEmpty()) return false;

        String[] parts = allowed.split(",");
        for (String p : parts) {
            String trimmed = p.trim();
            if (!trimmed.isEmpty() && ssid.equalsIgnoreCase(trimmed)) {
                return true;
            }
        }
        return false;
    }

    private void startWifiMonitoring() {
        try {
            ConnectivityManager cm = (ConnectivityManager) context.getSystemService(Context.CONNECTIVITY_SERVICE);
            if (cm == null) return;

            NetworkRequest request = new NetworkRequest.Builder()
                .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                .build();

            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                networkCallback = new ConnectivityManager.NetworkCallback(ConnectivityManager.NetworkCallback.FLAG_INCLUDE_LOCATION_INFO) {
                    @Override
                    public void onCapabilitiesChanged(@NonNull Network network, @NonNull NetworkCapabilities caps) {
                        WifiInfo wifiInfo = caps.getTransportInfo() instanceof WifiInfo ? (WifiInfo) caps.getTransportInfo() : null;
                        mainHandler.post(() -> handleWifiChanged(wifiInfo));
                    }

                    @Override
                    public void onAvailable(@NonNull Network network) {
                        mainHandler.postDelayed(() -> handleWifiChanged(null), 1200);
                    }

                    @Override
                    public void onLost(@NonNull Network network) {
                        mainHandler.post(() -> {
                            currentSsid = "Not Connected";
                            currentBssid = "";
                            officeWifiConnected = false;
                            if (listener != null) {
                                listener.onWifiStatusChanged("Not Connected", "", false, false);
                            }
                        });
                    }
                };
            } else {
                networkCallback = new ConnectivityManager.NetworkCallback() {
                    @Override
                    public void onAvailable(@NonNull Network network) {
                        mainHandler.postDelayed(() -> handleWifiChanged(null), 1200);
                    }

                    @Override
                    public void onLost(@NonNull Network network) {
                        mainHandler.post(() -> {
                            currentSsid = "Not Connected";
                            currentBssid = "";
                            officeWifiConnected = false;
                            if (listener != null) {
                                listener.onWifiStatusChanged("Not Connected", "", false, false);
                            }
                        });
                    }
                };
            }

            cm.registerNetworkCallback(request, networkCallback);
        } catch (Exception ignored) { }
    }

    private void handleWifiChanged(WifiInfo info) {
        evaluateWifiState(info);
        if (officeWifiConnected && !mockDetected && prefs.isAutoClockInEnabled() && prefs.isLoggedIn() && !prefs.isClockedIn()) {
            if (listener != null) {
                listener.onOfficeWifiAutoClockInTriggered(currentSsid);
            }
        }
    }

    private void stopWifiMonitoring() {
        try {
            if (networkCallback != null) {
                ConnectivityManager cm = (ConnectivityManager) context.getSystemService(Context.CONNECTIVITY_SERVICE);
                if (cm != null) {
                    cm.unregisterNetworkCallback(networkCallback);
                }
                networkCallback = null;
            }
        } catch (Exception ignored) { }
    }

    private void startLocationUpdates() {
        if (!hasLocationPermission()) {
            return;
        }

        try {
            locationManager = (LocationManager) context.getSystemService(Context.LOCATION_SERVICE);
            if (locationManager == null) return;

            locationListener = new LocationListener() {
                @Override
                public void onLocationChanged(@NonNull Location location) {
                    evaluateLocation(location);
                }

                @Override
                public void onStatusChanged(String provider, int status, Bundle extras) {}
                @Override
                public void onProviderEnabled(@NonNull String provider) { checkCurrentStatus(); }
                @Override
                public void onProviderDisabled(@NonNull String provider) {}
            };

            if (locationManager.isProviderEnabled(LocationManager.GPS_PROVIDER)) {
                locationManager.requestLocationUpdates(LocationManager.GPS_PROVIDER, 12000, 8, locationListener, Looper.getMainLooper());
            }
            if (locationManager.isProviderEnabled(LocationManager.NETWORK_PROVIDER)) {
                locationManager.requestLocationUpdates(LocationManager.NETWORK_PROVIDER, 12000, 8, locationListener, Looper.getMainLooper());
            }
        } catch (Exception ignored) { }
    }

    private void stopLocationUpdates() {
        try {
            if (locationManager != null && locationListener != null) {
                locationManager.removeUpdates(locationListener);
                locationListener = null;
            }
        } catch (Exception ignored) { }
    }

    public Location getLastKnownLocation() {
        if (!hasLocationPermission()) {
            return null;
        }

        try {
            LocationManager lm = (LocationManager) context.getSystemService(Context.LOCATION_SERVICE);
            if (lm == null) return null;

            Location gps = lm.getLastKnownLocation(LocationManager.GPS_PROVIDER);
            Location net = lm.getLastKnownLocation(LocationManager.NETWORK_PROVIDER);

            if (gps != null && net != null) {
                return (gps.getTime() >= net.getTime()) ? gps : net;
            }
            return (gps != null) ? gps : net;
        } catch (Exception ignored) {
            return null;
        }
    }

    private void evaluateLocation(Location loc) {
        if (loc == null) return;

        boolean isMock;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            isMock = loc.isMock();
        } else {
            isMock = loc.isFromMockProvider();
        }

        if (isMock) {
            mockDetected = true;
            insideGeofence = false;
            lastDistanceMeters = -1;
            if (listener != null) {
                listener.onLocationUpdated(loc, -1, false, true);
            }
            return;
        }

        mockDetected = false;
        lastValidLocation = loc;

        double officeLat = prefs.getOfficeLatitude();
        double officeLng = prefs.getOfficeLongitude();
        int radius = prefs.getOfficeRadiusMeters();

        float[] results = new float[1];
        Location.distanceBetween(loc.getLatitude(), loc.getLongitude(), officeLat, officeLng, results);
        double distance = results[0];
        boolean inside = distance <= radius;

        lastDistanceMeters = distance;
        insideGeofence = inside;

        if (listener != null) {
            listener.onLocationUpdated(loc, distance, inside, false);
        }
    }
}
