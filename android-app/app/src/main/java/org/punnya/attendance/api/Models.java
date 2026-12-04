package org.punnya.attendance.api;

public class Models {

    public interface ApiCallback<T> {
        void onSuccess(T result);
        void onError(String error);
    }

    public static class LoginResult {
        public boolean success;
        public String token;
        public String userId;
        public String email;
        public String username;
        public String fullName;
        public String role;
        public String workMode;
        public String stationId;
        public String error;
    }

    public static class ShiftInfo {
        public boolean isClockedIn;
        public String status;
        public long clockInEpoch;
        public double totalHoursToday;
        public String totalTimeFormatted;
        public String activeTimeFormatted;
        public String stationId;
        public String error;
        public int priorSecondsToday;
        public int totalSecondsToday;
    }

    public static class TaskItem {
        public String id;
        public String taskCode;
        public String title;
        public String description;
        public String priority; // URGENT, HIGH, MEDIUM, NORMAL, LOW
        public String status;   // PENDING, IN_PROGRESS, DELIVERED, COMPLETED
        public String dueDate;
        public boolean deliverableRequired;
        public String deliverableUrl;
        public String deliverableFileName;
    }

    public static class LeaveItem {
        public String id;
        public String leaveType;
        public String startDate;
        public String endDate;
        public int totalDays;
        public String reason;
        public String status; // PENDING, APPROVED, REJECTED
        public String reviewerName;
        public String reviewComments;
        public String createdAt;
    }

    public static class ActionResult {
        public boolean success;
        public String message;

        public ActionResult(boolean success, String message) {
            this.success = success;
            this.message = message;
        }
    }
}
