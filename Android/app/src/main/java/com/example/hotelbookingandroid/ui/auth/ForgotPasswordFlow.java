package com.example.hotelbookingandroid.ui.auth;

import android.text.InputType;
import android.util.Patterns;

import androidx.appcompat.app.AppCompatActivity;

import com.example.hotelbookingandroid.R;
import com.example.hotelbookingandroid.core.util.PasswordRules;
import com.example.hotelbookingandroid.core.util.UiUtils;
import com.example.hotelbookingandroid.data.repository.AuthRepository;
import com.example.hotelbookingandroid.ui.common.FormDialog;
import com.example.hotelbookingandroid.ui.common.SingleObserver;
import com.google.android.material.textfield.TextInputLayout;

/** Quên mật khẩu: nhập email → nhận mã 6 số qua email → đặt mật khẩu mới. */
final class ForgotPasswordFlow {
    private final AppCompatActivity activity;
    private final AuthRepository repository = new AuthRepository();

    ForgotPasswordFlow(AppCompatActivity activity) { this.activity = activity; }

    void start(String initialEmail) {
        FormDialog form = new FormDialog(activity);
        TextInputLayout email = form.field(R.string.email,
                InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS, initialEmail);
        form.show(R.string.forgot_password, activity.getString(R.string.forgot_message), R.string.send_code, () -> {
            String value = FormDialog.text(email).trim();
            boolean valid = Patterns.EMAIL_ADDRESS.matcher(value).matches();
            email.setError(valid ? null : activity.getString(R.string.err_email));
            if (!valid) return;
            SingleObserver.observe(activity, repository.requestPasswordOtp(value), res -> {
                form.busy(res.isLoading());
                if (res.isError()) form.error(res.message);
                if (res.isSuccess() && res.data != null) {
                    form.dismiss();
                    reset(value, res.data.challengeId);
                }
            });
        });
    }

    private void reset(String email, String challengeId) {
        FormDialog form = new FormDialog(activity);
        TextInputLayout code = form.field(R.string.otp_code, InputType.TYPE_CLASS_NUMBER, "");
        TextInputLayout password = form.field(R.string.new_password, FormDialog.PASSWORD, "");
        TextInputLayout confirm = form.field(R.string.confirm_password, FormDialog.PASSWORD, "");
        form.show(R.string.reset_password, activity.getString(R.string.otp_sent, email), R.string.reset_password, () -> {
            String otp = FormDialog.text(code).trim();
            String next = FormDialog.text(password);
            String problem = PasswordRules.problem(next);
            boolean codeOk = otp.matches("[0-9]{6}");
            boolean same = next.equals(FormDialog.text(confirm));
            code.setError(codeOk ? null : activity.getString(R.string.err_otp));
            password.setError(problem);
            confirm.setError(same ? null : activity.getString(R.string.err_password_mismatch));
            if (!codeOk || problem != null || !same) return;
            SingleObserver.observe(activity, repository.resetPassword(challengeId, otp, next), res -> {
                form.busy(res.isLoading());
                if (res.isError()) form.error(res.message);
                if (res.isSuccess()) {
                    form.dismiss();
                    UiUtils.toast(activity, activity.getString(R.string.reset_done));
                }
            });
        });
    }
}
