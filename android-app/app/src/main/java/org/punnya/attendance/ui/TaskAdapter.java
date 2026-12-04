package org.punnya.attendance.ui;

import android.graphics.Color;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.TextView;

import androidx.annotation.NonNull;
import androidx.recyclerview.widget.RecyclerView;

import org.punnya.attendance.R;
import org.punnya.attendance.api.Models;

import java.util.ArrayList;
import java.util.List;

public class TaskAdapter extends RecyclerView.Adapter<TaskAdapter.TaskViewHolder> {

    public interface TaskActionCallback {
        void onUpdateStatus(Models.TaskItem task, String nextStatus);
        void onAttachDeliverable(Models.TaskItem task);
    }

    private final List<Models.TaskItem> tasks = new ArrayList<>();
    private final TaskActionCallback callback;

    public TaskAdapter(TaskActionCallback callback) {
        this.callback = callback;
    }

    public void setTasks(List<Models.TaskItem> newTasks) {
        tasks.clear();
        if (newTasks != null) {
            tasks.addAll(newTasks);
        }
        notifyDataSetChanged();
    }

    @NonNull
    @Override
    public TaskViewHolder onCreateViewHolder(@NonNull ViewGroup parent, int viewType) {
        View view = LayoutInflater.from(parent.getContext()).inflate(R.layout.item_task, parent, false);
        return new TaskViewHolder(view);
    }

    @Override
    public void onBindViewHolder(@NonNull TaskViewHolder holder, int position) {
        holder.bind(tasks.get(position), callback);
    }

    @Override
    public int getItemCount() {
        return tasks.size();
    }

    static class TaskViewHolder extends RecyclerView.ViewHolder {
        TextView txtTaskCode, txtPriority, txtStatus, txtTitle, txtDesc, txtDeliverable, txtDueDate;
        Button btnAttachProof, btnUpdate;

        TaskViewHolder(@NonNull View itemView) {
            super(itemView);
            txtTaskCode = itemView.findViewById(R.id.txtTaskCode);
            txtPriority = itemView.findViewById(R.id.txtTaskPriority);
            txtStatus = itemView.findViewById(R.id.txtTaskStatus);
            txtTitle = itemView.findViewById(R.id.txtTaskTitle);
            txtDesc = itemView.findViewById(R.id.txtTaskDesc);
            txtDeliverable = itemView.findViewById(R.id.txtTaskDeliverable);
            txtDueDate = itemView.findViewById(R.id.txtTaskDueDate);
            btnAttachProof = itemView.findViewById(R.id.btnAttachProof);
            btnUpdate = itemView.findViewById(R.id.btnUpdateTask);
        }

        void bind(Models.TaskItem task, TaskActionCallback callback) {
            if (task.taskCode != null && !task.taskCode.isEmpty()) {
                txtTaskCode.setVisibility(View.VISIBLE);
                txtTaskCode.setText(task.taskCode);
            } else {
                txtTaskCode.setVisibility(View.GONE);
            }

            txtTitle.setText(task.title);
            txtDesc.setText(task.description != null && !task.description.isEmpty() ? task.description : "No description provided");

            String prio = task.priority != null ? task.priority.toUpperCase() : "MEDIUM";
            txtPriority.setText(prio);
            if (prio.contains("URGENT")) {
                txtPriority.setTextColor(Color.parseColor("#FF3B30"));
                txtPriority.setBackgroundColor(Color.parseColor("#2E1416"));
            } else if (prio.contains("HIGH")) {
                txtPriority.setTextColor(Color.parseColor("#FF9F0A"));
                txtPriority.setBackgroundColor(Color.parseColor("#2E2212"));
            } else {
                txtPriority.setTextColor(Color.parseColor("#86868B"));
                txtPriority.setBackgroundColor(Color.parseColor("#1C1C1E"));
            }

            boolean hasDeliverable = task.deliverableUrl != null && !task.deliverableUrl.trim().isEmpty();
            String status = task.status != null ? task.status.toUpperCase() : "PENDING";
            txtStatus.setText(status.replace("_", " "));

            if (status.contains("COMPLETED") || status.contains("DONE")) {
                txtStatus.setTextColor(Color.parseColor("#34C759"));
                txtStatus.setBackgroundColor(Color.parseColor("#132A1C"));
                btnUpdate.setVisibility(View.GONE);
                btnAttachProof.setVisibility(View.GONE);
                if (hasDeliverable) {
                    txtDeliverable.setVisibility(View.VISIBLE);
                    txtDeliverable.setText("✓ Deliverable: " + (task.deliverableFileName != null && !task.deliverableFileName.isEmpty() ? task.deliverableFileName : task.deliverableUrl));
                    txtDeliverable.setTextColor(Color.parseColor("#34C759"));
                } else {
                    txtDeliverable.setVisibility(View.GONE);
                }
            } else if (status.contains("IN_PROGRESS")) {
                txtStatus.setTextColor(Color.parseColor("#2997FF"));
                txtStatus.setBackgroundColor(Color.parseColor("#122336"));

                if (task.deliverableRequired && !hasDeliverable) {
                    txtDeliverable.setVisibility(View.VISIBLE);
                    txtDeliverable.setText("⚠ Deliverable link required before completion");
                    txtDeliverable.setTextColor(Color.parseColor("#FF9F0A"));
                    btnAttachProof.setVisibility(View.VISIBLE);
                    btnAttachProof.setOnClickListener(v -> callback.onAttachDeliverable(task));
                    btnUpdate.setVisibility(View.VISIBLE);
                    btnUpdate.setText("Attach & Complete");
                    btnUpdate.setOnClickListener(v -> callback.onAttachDeliverable(task));
                } else {
                    if (hasDeliverable) {
                        txtDeliverable.setVisibility(View.VISIBLE);
                        txtDeliverable.setText("✓ Deliverable attached");
                        txtDeliverable.setTextColor(Color.parseColor("#34C759"));
                    } else {
                        txtDeliverable.setVisibility(View.GONE);
                    }
                    btnAttachProof.setVisibility(View.VISIBLE);
                    btnAttachProof.setOnClickListener(v -> callback.onAttachDeliverable(task));
                    btnUpdate.setVisibility(View.VISIBLE);
                    btnUpdate.setText("Mark Done ✓");
                    btnUpdate.setOnClickListener(v -> callback.onUpdateStatus(task, "COMPLETED"));
                }
            } else {
                txtStatus.setTextColor(Color.parseColor("#FF9F0A"));
                txtStatus.setBackgroundColor(Color.parseColor("#2E2212"));
                txtDeliverable.setVisibility(task.deliverableRequired ? View.VISIBLE : View.GONE);
                if (task.deliverableRequired) {
                    txtDeliverable.setText(hasDeliverable ? "✓ Deliverable attached" : "Deliverable required");
                    txtDeliverable.setTextColor(Color.parseColor(hasDeliverable ? "#34C759" : "#86868B"));
                }
                btnAttachProof.setVisibility(View.GONE);
                btnUpdate.setVisibility(View.VISIBLE);
                btnUpdate.setText("Start Task ▶");
                btnUpdate.setOnClickListener(v -> callback.onUpdateStatus(task, "IN_PROGRESS"));
            }

            if (task.dueDate != null && !task.dueDate.isEmpty() && !"null".equalsIgnoreCase(task.dueDate)) {
                String due = task.dueDate.length() >= 10 ? task.dueDate.substring(0, 10) : task.dueDate;
                txtDueDate.setText("Due: " + due);
            } else {
                txtDueDate.setText("No due date");
            }
        }
    }
}
