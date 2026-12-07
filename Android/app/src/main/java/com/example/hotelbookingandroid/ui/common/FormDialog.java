package com.example.hotelbookingandroid.ui.common;

import android.content.Context;
import android.text.InputType;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import androidx.annotation.StringRes;
import androidx.appcompat.app.AlertDialog;

import com.example.hotelbookingandroid.R;
import com.google.android.material.dialog.MaterialAlertDialogBuilder;
import com.google.android.material.textfield.TextInputEditText;
import com.google.android.material.textfield.TextInputLayout;

/** Hộp thoại biểu mẫu nhỏ: không tự đóng khi bấm nút chính, để giữ dữ liệu nếu nhập sai hoặc server báo lỗi. */
public final class FormDialog {
    public static final int PASSWORD = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD;

    private final Context context;
    private final LinearLayout layout;
    private final TextView error;
    private AlertDialog dialog;

    public FormDialog(Context context) {
        this.context = context;
        layout = new LinearLayout(context);
        layout.setOrientation(LinearLayout.VERTICAL);
        int pad = dp(24);
        layout.setPadding(pad, dp(8), pad, 0);
        error = new TextView(context);
        error.setTextColor(context.getColor(R.color.md_error));
    }

    public TextInputLayout field(@StringRes int hint, int inputType, String value) {
        TextInputLayout til = new TextInputLayout(context);
        TextInputEditText edit = new TextInputEditText(til.getContext());
        til.setHint(context.getString(hint));
        edit.setInputType(inputType);
        edit.setText(value);
        til.addView(edit);
        if (inputType == PASSWORD) til.setEndIconMode(TextInputLayout.END_ICON_PASSWORD_TOGGLE);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(10);
        layout.addView(til, lp);
        return til;
    }

    public static String text(TextInputLayout til) {
        return til.getEditText() == null ? "" : til.getEditText().getText().toString();
    }

    public void show(@StringRes int title, String message, @StringRes int action, Runnable onSubmit) {
        layout.addView(error);
        ScrollView scroll = new ScrollView(context);
        scroll.addView(layout);
        dialog = new MaterialAlertDialogBuilder(context)
                .setTitle(title)
                .setMessage(message)
                .setView(scroll)
                .setNegativeButton(R.string.cancel, null)
                .setPositiveButton(action, null)
                .create();
        dialog.setCanceledOnTouchOutside(false);
        dialog.show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            error.setText("");
            onSubmit.run();
        });
    }

    public void busy(boolean busy) {
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(!busy);
    }

    public void error(String message) { error.setText(message); }

    public void dismiss() { dialog.dismiss(); }

    private int dp(int value) { return (int) (value * context.getResources().getDisplayMetrics().density); }
}
