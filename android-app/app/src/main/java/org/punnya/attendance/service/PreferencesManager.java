package org.punnya.attendance.service;

import android.content.Context;
import android.content.SharedPreferences;

public class PreferencesManager {
    private static final String PREF_NAME = "phf_attendance_prefs";
    private static final String KEY_TOKEN = "auth_token";
    private static final String KEY_USER_ID = "user_id";
    private static final String KEY_USER_EMAIL = "user_email";
    private static final String KEY_USER_USERNAME = "user_username";
    private static final String KEY_USER_NAME = "user_name";
    private static final String KEY_USER_ROLE = "user_role";
    private static final String KEY_WORK_MODE = "user_work_mode";
    private static final String KEY_STATION_ID = "user_station_id";

    private static final String KEY_REMEMBER_CREDS = "remember_credentials";
    private static final String KEY_SAVED_IDENTIFIER = "saved_identifier";
    private static final String KEY_SAVED_PASSWORD = "saved_password";
    private static final String KEY_SESSION_PASSWORD = "session_password";

    private static final String KEY_OFFICE_SSIDS = "office_wifi_ssids";
    private static final String KEY_OFFICE_LAT = "office_latitude";
    private static final String KEY_OFFICE_LNG = "office_longitude";
    private static final String KEY_OFFICE_RADIUS = "office_radius_meters";
    private static final String KEY_STRICT_PRESENCE = "strict_office_presence";
    private static final String KEY_AUTO_CLOCK_IN = "auto_clock_in_enabled";
    private static final String KEY_IS_CLOCKED_IN = "is_clocked_in";
    private static final String KEY_CLOCK_IN_EPOCH = "clock_in_epoch";
    private static final String KEY_API_URL = "api_url";

    // Default configuration
    public static final String DEFAULT_API_URL = "https://punnya-api.onrender.com";
    public static final String DEFAULT_OFFICE_SSIDS = "Saaol_Office, PHF-Staff, Punnya-Staff, Saaol-Internal, Saaol-Guest";
    public static final double DEFAULT_OFFICE_LAT = 28.5355;
    public static final double DEFAULT_OFFICE_LNG = 77.2510;
    public static final int DEFAULT_OFFICE_RADIUS = 100; // meters

    private final SharedPreferences prefs;

    public PreferencesManager(Context context) {
        this.prefs = context.getSharedPreferences(PREF_NAME, Context.MODE_PRIVATE);
    }

    public String getToken() {
        return prefs.getString(KEY_TOKEN, null);
    }

    public void setToken(String token) {
        prefs.edit().putString(KEY_TOKEN, token).apply();
    }

    public void clearAuth() {
        prefs.edit()
            .remove(KEY_TOKEN)
            .remove(KEY_USER_ID)
            .remove(KEY_USER_EMAIL)
            .remove(KEY_USER_USERNAME)
            .remove(KEY_USER_NAME)
            .remove(KEY_USER_ROLE)
            .remove(KEY_WORK_MODE)
            .remove(KEY_STATION_ID)
            .remove(KEY_SESSION_PASSWORD)
            .remove(KEY_IS_CLOCKED_IN)
            .remove(KEY_CLOCK_IN_EPOCH)
            .apply();
    }

    public boolean isLoggedIn() {
        return getToken() != null && !getToken().trim().isEmpty();
    }

    public String getUserId() {
        return prefs.getString(KEY_USER_ID, "");
    }

    public void setUserId(String userId) {
        prefs.edit().putString(KEY_USER_ID, userId != null ? userId : "").apply();
    }

    public String getUserEmail() {
        return prefs.getString(KEY_USER_EMAIL, "");
    }

    public void setUserEmail(String email) {
        prefs.edit().putString(KEY_USER_EMAIL, email != null ? email : "").apply();
    }

    public String getUsername() {
        return prefs.getString(KEY_USER_USERNAME, "");
    }

    public void setUsername(String username) {
        prefs.edit().putString(KEY_USER_USERNAME, username != null ? username : "").apply();
    }

    public String getUserName() {
        return prefs.getString(KEY_USER_NAME, "Staff Member");
    }

    public void setUserName(String name) {
        prefs.edit().putString(KEY_USER_NAME, name != null ? name : "Staff Member").apply();
    }

    public String getUserRole() {
        return prefs.getString(KEY_USER_ROLE, "EMPLOYEE");
    }

    public void setUserRole(String role) {
        prefs.edit().putString(KEY_USER_ROLE, role != null && !role.isEmpty() ? role : "EMPLOYEE").apply();
    }

    public String getWorkMode() {
        return prefs.getString(KEY_WORK_MODE, "IN_OFFICE");
    }

    public void setWorkMode(String workMode) {
        prefs.edit().putString(KEY_WORK_MODE, workMode != null && !workMode.isEmpty() ? workMode : "IN_OFFICE").apply();
    }

    public boolean isRemoteWorkMode() {
        String mode = getWorkMode();
        return "REMOTE_WFH".equalsIgnoreCase(mode) || "HYBRID".equalsIgnoreCase(mode);
    }

    public String getStationId() {
        return prefs.getString(KEY_STATION_ID, "");
    }

    public void setStationId(String stationId) {
        prefs.edit().putString(KEY_STATION_ID, stationId != null ? stationId : "").apply();
    }

    public boolean isRememberCredentials() {
        return prefs.getBoolean(KEY_REMEMBER_CREDS, true);
    }

    public void saveCredentials(String identifier, String password, boolean remember) {
        SharedPreferences.Editor editor = prefs.edit()
            .putBoolean(KEY_REMEMBER_CREDS, remember)
            .putString(KEY_SESSION_PASSWORD, password != null ? password : "");

        if (remember) {
            editor.putString(KEY_SAVED_IDENTIFIER, identifier != null ? identifier : "")
                  .putString(KEY_SAVED_PASSWORD, password != null ? password : "");
        } else {
            editor.remove(KEY_SAVED_IDENTIFIER)
                  .remove(KEY_SAVED_PASSWORD);
        }
        editor.apply();
    }

    public void updatePasswordLocally(String newPassword, boolean saveToDevice) {
        SharedPreferences.Editor editor = prefs.edit()
            .putString(KEY_SESSION_PASSWORD, newPassword != null ? newPassword : "");

        if (saveToDevice) {
            String id = getSavedIdentifier();
            if (id.isEmpty()) id = getUserEmail();
            editor.putBoolean(KEY_REMEMBER_CREDS, true)
                  .putString(KEY_SAVED_IDENTIFIER, id)
                  .putString(KEY_SAVED_PASSWORD, newPassword != null ? newPassword : "");
        }
        editor.apply();
    }

    public String getSavedIdentifier() {
        return prefs.getString(KEY_SAVED_IDENTIFIER, "");
    }

    public String getSavedPassword() {
        return prefs.getString(KEY_SAVED_PASSWORD, "");
    }

    public String getViewablePassword() {
        String sessionPass = prefs.getString(KEY_SESSION_PASSWORD, "");
        if (!sessionPass.isEmpty()) return sessionPass;
        return isRememberCredentials() ? getSavedPassword() : "";
    }

    public String getOfficeWifiSsids() {
        return prefs.getString(KEY_OFFICE_SSIDS, DEFAULT_OFFICE_SSIDS);
    }

    public void setOfficeWifiSsids(String ssids) {
        prefs.edit().putString(KEY_OFFICE_SSIDS, ssids).apply();
    }

    public double getOfficeLatitude() {
        try {
            return Double.parseDouble(prefs.getString(KEY_OFFICE_LAT, String.valueOf(DEFAULT_OFFICE_LAT)));
        } catch (Exception e) {
            return DEFAULT_OFFICE_LAT;
        }
    }

    public void setOfficeLatitude(double lat) {
        prefs.edit().putString(KEY_OFFICE_LAT, String.valueOf(lat)).apply();
    }

    public double getOfficeLongitude() {
        try {
            return Double.parseDouble(prefs.getString(KEY_OFFICE_LNG, String.valueOf(DEFAULT_OFFICE_LNG)));
        } catch (Exception e) {
            return DEFAULT_OFFICE_LNG;
        }
    }

    public void setOfficeLongitude(double lng) {
        prefs.edit().putString(KEY_OFFICE_LNG, String.valueOf(lng)).apply();
    }

    public int getOfficeRadiusMeters() {
        return prefs.getInt(KEY_OFFICE_RADIUS, DEFAULT_OFFICE_RADIUS);
    }

    public void setOfficeRadiusMeters(int radius) {
        prefs.edit().putInt(KEY_OFFICE_RADIUS, Math.max(15, radius)).apply();
    }

    public boolean isStrictOfficePresenceRequired() {
        return prefs.getBoolean(KEY_STRICT_PRESENCE, true);
    }

    public void setStrictOfficePresenceRequired(boolean strict) {
        prefs.edit().putBoolean(KEY_STRICT_PRESENCE, strict).apply();
    }

    public boolean isAutoClockInEnabled() {
        return prefs.getBoolean(KEY_AUTO_CLOCK_IN, true);
    }

    public void setAutoClockInEnabled(boolean enabled) {
        prefs.edit().putBoolean(KEY_AUTO_CLOCK_IN, enabled).apply();
    }

    public boolean isClockedIn() {
        return prefs.getBoolean(KEY_IS_CLOCKED_IN, false);
    }

    public void setClockedIn(boolean clockedIn) {
        prefs.edit().putBoolean(KEY_IS_CLOCKED_IN, clockedIn).apply();
    }

    public long getClockInEpoch() {
        return prefs.getLong(KEY_CLOCK_IN_EPOCH, 0);
    }

    public void setClockInEpoch(long epochMillis) {
        prefs.edit().putLong(KEY_CLOCK_IN_EPOCH, epochMillis).apply();
    }

    public String getApiUrl() {
        return prefs.getString(KEY_API_URL, DEFAULT_API_URL);
    }

    public void setApiUrl(String url) {
        prefs.edit().putString(KEY_API_URL, url).apply();
    }
}
