package org.punnya.attendance.api;

import android.os.Handler;
import android.os.Looper;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.time.Instant;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class ApiClient {
    public static final String ERR_UNAUTHORIZED = "SESSION_EXPIRED";

    private final String baseUrl;
    private final ExecutorService executor = Executors.newCachedThreadPool();
    private final Handler mainHandler = new Handler(Looper.getMainLooper());

    public ApiClient(String baseUrl) {
        this.baseUrl = baseUrl.endsWith("/") ? baseUrl.substring(0, baseUrl.length() - 1) : baseUrl;
    }

    public void login(String emailOrUsername, String password, Models.ApiCallback<Models.LoginResult> callback) {
        executor.execute(() -> {
            try {
                JSONObject payload = new JSONObject();
                payload.put("email", emailOrUsername.trim());
                payload.put("password", password);

                HttpResult res = makeRequest("POST", "/api/v1/auth/login", null, payload.toString());
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    JSONObject json = new JSONObject(res.body);
                    Models.LoginResult r = new Models.LoginResult();
                    r.success = true;
                    r.token = json.optString("token");
                    JSONObject user = json.optJSONObject("user");
                    if (user != null) {
                        r.userId = user.optString("id");
                        r.email = user.optString("email");
                        r.username = user.isNull("username") ? "" : user.optString("username", "");
                        r.fullName = user.optString("fullName");
                        r.role = user.optString("role", "EMPLOYEE");
                        r.workMode = user.optString("workMode", "IN_OFFICE");
                        r.stationId = user.isNull("stationId") ? "" : user.optString("stationId", "");
                    }
                    postSuccess(callback, r);
                } else {
                    String err = parseErrorMessage(res.body, "Login failed. Invalid credentials.");
                    postError(callback, err);
                }
            } catch (Exception ex) {
                postError(callback, "Network error: " + ex.getMessage());
            }
        });
    }

    public void getCurrentShift(String token, Models.ApiCallback<Models.ShiftInfo> callback) {
        executor.execute(() -> {
            try {
                HttpResult res = makeRequest("GET", "/api/v1/shifts/current", token, null);
                if (res.statusCode == 401) {
                    postError(callback, ERR_UNAUTHORIZED);
                    return;
                }
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    postSuccess(callback, parseShiftInfo(new JSONObject(res.body), ""));
                } else {
                    postError(callback, "Failed to load shift status: HTTP " + res.statusCode);
                }
            } catch (Exception ex) {
                postError(callback, "Error: " + ex.getMessage());
            }
        });
    }

    public void clockIn(String token, String stationId, Models.ApiCallback<Models.ShiftInfo> callback) {
        executor.execute(() -> {
            try {
                JSONObject payload = new JSONObject();
                String resolvedStation = stationId != null && !stationId.isEmpty() ? stationId : "MOBILE-WIFI";
                payload.put("stationId", resolvedStation);

                HttpResult res = makeRequest("POST", "/api/v1/shifts/clock-in", token, payload.toString());
                if (res.statusCode == 401) {
                    postError(callback, ERR_UNAUTHORIZED);
                    return;
                }
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    Models.ShiftInfo s = parseShiftInfo(new JSONObject(res.body), resolvedStation);
                    s.isClockedIn = true;
                    s.status = "ACTIVE";
                    if (s.clockInEpoch <= 0) {
                        s.clockInEpoch = System.currentTimeMillis();
                    }
                    postSuccess(callback, s);
                } else {
                    postError(callback, parseErrorMessage(res.body, "Failed to clock in"));
                }
            } catch (Exception ex) {
                postError(callback, "Network error clocking in: " + ex.getMessage());
            }
        });
    }

    public void clockOut(String token, String stationId, Models.ApiCallback<Models.ShiftInfo> callback) {
        executor.execute(() -> {
            try {
                JSONObject payload = new JSONObject();
                String resolvedStation = stationId != null && !stationId.isEmpty() ? stationId : "MOBILE-WIFI";
                payload.put("stationId", resolvedStation);

                HttpResult res = makeRequest("POST", "/api/v1/shifts/clock-out", token, payload.toString());
                if (res.statusCode == 401) {
                    postError(callback, ERR_UNAUTHORIZED);
                    return;
                }
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    Models.ShiftInfo s = parseShiftInfo(new JSONObject(res.body), resolvedStation);
                    s.isClockedIn = false;
                    s.status = "COMPLETED";
                    postSuccess(callback, s);
                } else {
                    postError(callback, parseErrorMessage(res.body, "Failed to clock out"));
                }
            } catch (Exception ex) {
                postError(callback, "Network error clocking out: " + ex.getMessage());
            }
        });
    }

    public void sendHeartbeat(
        String token,
        String stationId,
        String userId,
        String userEmail,
        String fullName,
        String currentTaskCode,
        String windowTitle,
        String state
    ) {
        executor.execute(() -> {
            try {
                if (token == null || token.isEmpty()) return;
                JSONObject payload = new JSONObject();
                payload.put("stationId", stationId != null && !stationId.isEmpty() ? stationId : "MOBILE-APP");
                if (userId != null && !userId.isEmpty()) payload.put("userId", userId);
                if (userEmail != null && !userEmail.isEmpty()) payload.put("userEmail", userEmail);
                if (fullName != null && !fullName.isEmpty()) payload.put("userFullName", fullName);
                if (currentTaskCode != null && !currentTaskCode.isEmpty()) payload.put("currentTaskCode", currentTaskCode);
                payload.put("activeProcess", "Punnya Mobile App");
                payload.put("windowTitle", windowTitle != null ? windowTitle : "Android Attendance Desk");
                payload.put("state", state != null ? state : "ACTIVE");

                makeRequest("POST", "/api/v1/telemetry/heartbeat", token, payload.toString());
            } catch (Exception ignored) { }
        });
    }

    public void getMyTasks(String token, String userId, Models.ApiCallback<List<Models.TaskItem>> callback) {
        executor.execute(() -> {
            try {
                String endpoint = "/api/v1/tasks?includeUnassigned=true";
                if (userId != null && !userId.isEmpty()) {
                    endpoint += "&assignedTo=" + URLEncoder.encode(userId, "UTF-8");
                }

                HttpResult res = makeRequest("GET", endpoint, token, null);
                if (res.statusCode == 401) {
                    postError(callback, ERR_UNAUTHORIZED);
                    return;
                }
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    JSONArray arr = new JSONArray(res.body);
                    List<Models.TaskItem> tasks = new ArrayList<>();
                    for (int i = 0; i < arr.length(); i++) {
                        JSONObject obj = arr.getJSONObject(i);
                        Models.TaskItem t = new Models.TaskItem();
                        t.id = obj.optString("id");
                        t.taskCode = obj.optString("taskCode", "");
                        t.title = obj.optString("title", "Untitled Task");
                        t.description = obj.isNull("description") ? "" : obj.optString("description", "");
                        t.priority = obj.optString("priority", "MEDIUM");
                        t.status = obj.optString("status", "PENDING");
                        t.dueDate = obj.isNull("dueDate") ? "" : obj.optString("dueDate", "");
                        t.deliverableRequired = obj.optBoolean("deliverableRequired", false);
                        t.deliverableUrl = obj.isNull("deliverableUrl") ? "" : obj.optString("deliverableUrl", "");
                        t.deliverableFileName = obj.isNull("deliverableFileName") ? "" : obj.optString("deliverableFileName", "");
                        tasks.add(t);
                    }
                    postSuccess(callback, tasks);
                } else {
                    postError(callback, "Failed to load tasks: HTTP " + res.statusCode);
                }
            } catch (Exception ex) {
                postError(callback, "Error loading tasks: " + ex.getMessage());
            }
        });
    }

    public void attachDeliverableLink(
        String token,
        String taskId,
        String url,
        String fileName,
        Models.ApiCallback<Boolean> callback
    ) {
        executor.execute(() -> {
            try {
                JSONObject payload = new JSONObject();
                payload.put("url", url.trim());
                if (fileName != null && !fileName.trim().isEmpty()) {
                    payload.put("fileName", fileName.trim());
                }

                HttpResult res = makeRequest("POST", "/api/v1/tasks/" + taskId + "/attachments/link", token, payload.toString());
                if (res.statusCode == 401) {
                    postError(callback, ERR_UNAUTHORIZED);
                    return;
                }
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    postSuccess(callback, true);
                } else {
                    postError(callback, parseErrorMessage(res.body, "Failed to attach deliverable link"));
                }
            } catch (Exception ex) {
                postError(callback, "Error attaching deliverable: " + ex.getMessage());
            }
        });
    }

    public void updateTaskStatus(String token, String taskId, String newStatus, Models.ApiCallback<Boolean> callback) {
        executor.execute(() -> {
            try {
                JSONObject payload = new JSONObject();
                payload.put("status", newStatus);

                HttpResult res = makeRequest("PATCH", "/api/v1/tasks/" + taskId + "/status", token, payload.toString());
                if (res.statusCode == 401) {
                    postError(callback, ERR_UNAUTHORIZED);
                    return;
                }
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    postSuccess(callback, true);
                } else {
                    postError(callback, parseErrorMessage(res.body, "Failed to update task status"));
                }
            } catch (Exception ex) {
                postError(callback, "Error updating task: " + ex.getMessage());
            }
        });
    }

    public void getMyLeaves(String token, Models.ApiCallback<List<Models.LeaveItem>> callback) {
        executor.execute(() -> {
            try {
                HttpResult res = makeRequest("GET", "/api/v1/leaves/my", token, null);
                if (res.statusCode == 401) {
                    postError(callback, ERR_UNAUTHORIZED);
                    return;
                }
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    JSONArray arr = new JSONArray(res.body);
                    List<Models.LeaveItem> leaves = new ArrayList<>();
                    for (int i = 0; i < arr.length(); i++) {
                        JSONObject obj = arr.getJSONObject(i);
                        Models.LeaveItem item = new Models.LeaveItem();
                        item.id = obj.optString("id");
                        item.leaveType = obj.optString("leaveType", "CASUAL");
                        item.startDate = obj.optString("startDate", "");
                        item.endDate = obj.optString("endDate", "");
                        item.totalDays = obj.optInt("totalDays", 1);
                        item.reason = obj.optString("reason", "");
                        item.status = obj.optString("status", "PENDING");
                        item.reviewerName = obj.isNull("reviewerName") ? "" : obj.optString("reviewerName", "");
                        item.reviewComments = obj.isNull("reviewComments") ? "" : obj.optString("reviewComments", "");
                        item.createdAt = obj.optString("createdAt", "");
                        leaves.add(item);
                    }
                    postSuccess(callback, leaves);
                } else {
                    postError(callback, "Failed to load leaves: HTTP " + res.statusCode);
                }
            } catch (Exception ex) {
                postError(callback, "Error loading leaves: " + ex.getMessage());
            }
        });
    }

    public void applyLeave(
        String token,
        String leaveType,
        String startDateIso,
        String endDateIso,
        String reason,
        Models.ApiCallback<Boolean> callback
    ) {
        executor.execute(() -> {
            try {
                JSONObject payload = new JSONObject();
                payload.put("leaveType", leaveType);
                payload.put("startDate", startDateIso);
                payload.put("endDate", endDateIso);
                payload.put("reason", reason.trim());

                HttpResult res = makeRequest("POST", "/api/v1/leaves", token, payload.toString());
                if (res.statusCode == 401) {
                    postError(callback, ERR_UNAUTHORIZED);
                    return;
                }
                if (res.statusCode >= 200 && res.statusCode < 300) {
                    postSuccess(callback, true);
                } else {
                    postError(callback, parseErrorMessage(res.body, "Failed to submit leave request"));
                }
            } catch (Exception ex) {
                postError(callback, "Error submitting leave: " + ex.getMessage());
            }
        });
    }

    public void changePassword(
        String token,
        String currentPassword,
        String newPassword,
        Models.ApiCallback<Models.ActionResult> callback
    ) {
        executor.execute(() -> {
            try {
                JSONObject payload = new JSONObject();
                payload.put("currentPassword", currentPassword);
                payload.put("newPassword", newPassword);
                handlePasswordUpdate("/api/v1/auth/change-password", token, payload, callback);
            } catch (Exception ex) {
                postError(callback, "Network error: " + ex.getMessage());
            }
        });
    }

    public void selfResetPassword(
        String identifier,
        String currentPassword,
        String newPassword,
        Models.ApiCallback<Models.ActionResult> callback
    ) {
        executor.execute(() -> {
            try {
                JSONObject payload = new JSONObject();
                payload.put("identifier", identifier.trim());
                payload.put("currentPassword", currentPassword);
                payload.put("newPassword", newPassword);
                handlePasswordUpdate("/api/v1/auth/reset-password", null, payload, callback);
            } catch (Exception ex) {
                postError(callback, "Network error: " + ex.getMessage());
            }
        });
    }

    private void handlePasswordUpdate(
        String endpoint,
        String token,
        JSONObject payload,
        Models.ApiCallback<Models.ActionResult> callback
    ) throws Exception {
        HttpResult res = makeRequest("POST", endpoint, token, payload.toString());
        if (res.statusCode == 401) {
            postError(callback, "Session expired or unauthorized. Please sign in again.");
            return;
        }
        if (res.statusCode == 429) {
            postError(callback, "Too many attempts. Please wait a minute and try again.");
            return;
        }
        if (res.statusCode >= 200 && res.statusCode < 300) {
            String msg = parseErrorMessage(res.body, "Password updated successfully.");
            postSuccess(callback, new Models.ActionResult(true, msg));
        } else {
            postError(callback, parseErrorMessage(res.body, "Password update failed (HTTP " + res.statusCode + ")."));
        }
    }

    private Models.ShiftInfo parseShiftInfo(JSONObject json, String fallbackStation) {
        Models.ShiftInfo s = new Models.ShiftInfo();
        s.status = json.optString("status", "NOT_CLOCKED_IN");
        s.isClockedIn = "ACTIVE".equalsIgnoreCase(s.status);
        s.totalHoursToday = json.optDouble("totalHoursToday", 0.0);
        s.totalTimeFormatted = json.optString("totalTimeFormatted", "0h 0m");
        s.activeTimeFormatted = json.optString("activeTimeFormatted", "0h 0m");
        s.priorSecondsToday = json.optInt("priorSecondsToday", 0);
        s.totalSecondsToday = json.optInt("totalSecondsToday", 0);
        s.stationId = json.optString("stationId", fallbackStation);

        String clockInStr = json.optString("clockIn", null);
        if (clockInStr != null && !clockInStr.isEmpty() && !"null".equalsIgnoreCase(clockInStr)) {
            try {
                s.clockInEpoch = Instant.parse(clockInStr).toEpochMilli();
            } catch (Exception ignored) {
                s.clockInEpoch = System.currentTimeMillis();
            }
        }
        return s;
    }

    private HttpResult makeRequest(String method, String endpoint, String token, String jsonBody) throws Exception {
        URL url = new URL(baseUrl + endpoint);
        HttpURLConnection conn = (HttpURLConnection) url.openConnection();
        conn.setRequestMethod(method);
        conn.setConnectTimeout(15000);
        conn.setReadTimeout(20000);
        conn.setRequestProperty("Accept", "application/json");

        if (token != null && !token.isEmpty()) {
            conn.setRequestProperty("Authorization", "Bearer " + token);
        }

        if (jsonBody != null) {
            conn.setDoOutput(true);
            conn.setRequestProperty("Content-Type", "application/json; charset=UTF-8");
            try (OutputStream os = conn.getOutputStream()) {
                os.write(jsonBody.getBytes(StandardCharsets.UTF_8));
                os.flush();
            }
        }

        int code = conn.getResponseCode();
        InputStream is = (code >= 200 && code < 400) ? conn.getInputStream() : conn.getErrorStream();
        StringBuilder sb = new StringBuilder();
        if (is != null) {
            try (BufferedReader reader = new BufferedReader(new InputStreamReader(is, StandardCharsets.UTF_8))) {
                String line;
                while ((line = reader.readLine()) != null) {
                    sb.append(line);
                }
            }
        }

        return new HttpResult(code, sb.toString());
    }

    private String parseErrorMessage(String body, String fallback) {
        try {
            JSONObject json = new JSONObject(body);
            if (json.has("message")) return json.getString("message");
            if (json.has("error")) return json.getString("error");
        } catch (Exception ignored) { }
        return fallback;
    }

    private <T> void postSuccess(Models.ApiCallback<T> cb, T res) {
        mainHandler.post(() -> cb.onSuccess(res));
    }

    private <T> void postError(Models.ApiCallback<T> cb, String err) {
        mainHandler.post(() -> cb.onError(err));
    }

    private static class HttpResult {
        final int statusCode;
        final String body;

        HttpResult(int statusCode, String body) {
            this.statusCode = statusCode;
            this.body = body;
        }
    }
}
