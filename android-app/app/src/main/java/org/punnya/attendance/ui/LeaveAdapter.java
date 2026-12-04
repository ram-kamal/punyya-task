package org.punnya.attendance.ui;

import android.graphics.Color;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.TextView;

import androidx.annotation.NonNull;
import androidx.recyclerview.widget.RecyclerView;

import org.punnya.attendance.R;
import org.punnya.attendance.api.Models;

import java.util.ArrayList;
import java.util.List;

public class LeaveAdapter extends RecyclerView.Adapter<LeaveAdapter.LeaveViewHolder> {

    private final List<Models.LeaveItem> leaves = new ArrayList<>();

    public void setLeaves(List<Models.LeaveItem> newLeaves) {
        leaves.clear();
        if (newLeaves != null) {
            leaves.addAll(newLeaves);
        }
        notifyDataSetChanged();
    }

    @NonNull
    @Override
    public LeaveViewHolder onCreateViewHolder(@NonNull ViewGroup parent, int viewType) {
        View view = LayoutInflater.from(parent.getContext()).inflate(R.layout.item_leave, parent, false);
        return new LeaveViewHolder(view);
    }

    @Override
    public void onBindViewHolder(@NonNull LeaveViewHolder holder, int position) {
        holder.bind(leaves.get(position));
    }

    @Override
    public int getItemCount() {
        return leaves.size();
    }

    static class LeaveViewHolder extends RecyclerView.ViewHolder {
        TextView txtType, txtDays, txtStatus, txtDates, txtReason, txtNote;

        LeaveViewHolder(@NonNull View itemView) {
            super(itemView);
            txtType = itemView.findViewById(R.id.txtLeaveType);
            txtDays = itemView.findViewById(R.id.txtLeaveDays);
            txtStatus = itemView.findViewById(R.id.txtLeaveStatus);
            txtDates = itemView.findViewById(R.id.txtLeaveDates);
            txtReason = itemView.findViewById(R.id.txtLeaveReason);
            txtNote = itemView.findViewById(R.id.txtLeaveReviewerNote);
        }

        void bind(Models.LeaveItem item) {
            txtType.setText(item.leaveType != null ? item.leaveType.toUpperCase() : "CASUAL");
            txtDays.setText(item.totalDays + (item.totalDays == 1 ? " day" : " days"));

            String start = item.startDate != null && item.startDate.length() >= 10 ? item.startDate.substring(0, 10) : item.startDate;
            String end = item.endDate != null && item.endDate.length() >= 10 ? item.endDate.substring(0, 10) : item.endDate;
            txtDates.setText(start + "  →  " + end);
            txtReason.setText(item.reason != null ? item.reason : "");

            String status = item.status != null ? item.status.toUpperCase() : "PENDING";
            txtStatus.setText(status);
            if ("APPROVED".equals(status)) {
                txtStatus.setTextColor(Color.parseColor("#34C759"));
                txtStatus.setBackgroundColor(Color.parseColor("#132A1C"));
            } else if ("REJECTED".equals(status)) {
                txtStatus.setTextColor(Color.parseColor("#FF3B30"));
                txtStatus.setBackgroundColor(Color.parseColor("#2E1416"));
            } else {
                txtStatus.setTextColor(Color.parseColor("#FF9F0A"));
                txtStatus.setBackgroundColor(Color.parseColor("#2E2212"));
            }

            if (item.reviewComments != null && !item.reviewComments.trim().isEmpty()) {
                txtNote.setVisibility(View.VISIBLE);
                String by = (item.reviewerName != null && !item.reviewerName.isEmpty()) ? item.reviewerName + ": " : "Review: ";
                txtNote.setText(by + item.reviewComments);
            } else {
                txtNote.setVisibility(View.GONE);
            }
        }
    }
}
