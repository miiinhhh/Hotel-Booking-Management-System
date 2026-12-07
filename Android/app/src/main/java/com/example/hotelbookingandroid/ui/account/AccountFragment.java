package com.example.hotelbookingandroid.ui.account;

import android.content.Intent;
import android.net.Uri;
import android.text.InputType;
import android.widget.EditText;
import androidx.activity.result.ActivityResultLauncher;
import androidx.activity.result.contract.ActivityResultContracts;
import com.bumptech.glide.signature.ObjectKey;
import com.example.hotelbookingandroid.core.util.PasswordRules;
import com.example.hotelbookingandroid.data.model.auth.AccountRequests;
import com.example.hotelbookingandroid.ui.common.FormDialog;
import com.example.hotelbookingandroid.ui.common.SingleObserver;
import com.google.android.material.datepicker.CalendarConstraints;
import com.google.android.material.datepicker.DateValidatorPointBackward;
import com.google.android.material.datepicker.MaterialDatePicker;
import com.google.android.material.textfield.TextInputLayout;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;

import android.os.Bundle;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;

import androidx.annotation.NonNull;
import androidx.annotation.Nullable;
import androidx.fragment.app.Fragment;
import androidx.lifecycle.ViewModelProvider;

import com.bumptech.glide.Glide;
import com.example.hotelbookingandroid.R;
import com.example.hotelbookingandroid.core.network.ApiClient;
import com.example.hotelbookingandroid.core.session.SessionManager;
import com.example.hotelbookingandroid.core.util.DateUtils;
import com.example.hotelbookingandroid.core.util.UiUtils;
import com.example.hotelbookingandroid.data.model.auth.AccountProfile;
import com.example.hotelbookingandroid.databinding.FragmentAccountBinding;
import com.example.hotelbookingandroid.databinding.ViewInfoRowBinding;
import com.example.hotelbookingandroid.ui.auth.LoginActivity;
import com.google.android.material.dialog.MaterialAlertDialogBuilder;

/** Tab Tài khoản: thông tin cá nhân và đăng xuất. */
public class AccountFragment extends Fragment {
    private FragmentAccountBinding binding;
    private AccountViewModel viewModel;
    private static final int MAX_AVATAR_BYTES = 5 * 1024 * 1024;
    private AccountProfile current;
    /** Đổi sau mỗi lần tải ảnh lên để Glide không dùng ảnh cũ trong bộ nhớ đệm. */
    private static long avatarVersion;
    private final ActivityResultLauncher<String> pickAvatar = registerForActivityResult(
            new ActivityResultContracts.GetContent(), this::uploadAvatar);

    @Nullable
    @Override
    public View onCreateView(@NonNull LayoutInflater inflater, @Nullable ViewGroup container, @Nullable Bundle state) {
        binding = FragmentAccountBinding.inflate(inflater, container, false);
        return binding.getRoot();
    }

    @Override
    public void onViewCreated(@NonNull View view, @Nullable Bundle savedInstanceState) {
        viewModel = new ViewModelProvider(this).get(AccountViewModel.class);
        binding.loginRequired.btnLogin.setOnClickListener(v -> LoginActivity.start(requireContext()));
        binding.btnNotifications.setOnClickListener(v ->
                startActivity(new Intent(requireContext(), CustomerNotificationsActivity.class)));
        binding.btnEdit.setOnClickListener(v -> editProfile());
        binding.btnAvatar.setOnClickListener(v -> pickAvatar.launch("image/*"));
        binding.btnPassword.setOnClickListener(v -> changePassword());
        binding.btnLogout.setOnClickListener(v -> new MaterialAlertDialogBuilder(requireContext())
                .setMessage(R.string.logout_confirm)
                .setNegativeButton(R.string.cancel, null)
                .setPositiveButton(R.string.logout, (d, w) -> viewModel.logout())
                .show());

        viewModel.profile().observe(getViewLifecycleOwner(), res -> {
            UiUtils.visible(binding.progress, res.isLoading());
            if (res.isError()) UiUtils.toast(requireContext(), res.message);
            if (res.isSuccess() && res.data != null) render(res.data);
        });
        SessionManager.get().loggedInState().observe(getViewLifecycleOwner(), loggedIn -> {
            boolean in = Boolean.TRUE.equals(loggedIn);
            UiUtils.visible(binding.loginRequired.getRoot(), !in);
            UiUtils.visible(binding.content, in);
            if (in) viewModel.load();
        });
    }

    private void render(AccountProfile p) {
        current = p;
        binding.tvName.setText(p.fullName);
        bindRow(binding.rowEmail, R.drawable.ic_mail, R.string.email, p.email);
        bindRow(binding.rowPhone, R.drawable.ic_phone, R.string.phone,
                p.phone != null ? p.phone : getString(R.string.not_updated));
        bindRow(binding.rowDob, R.drawable.ic_cake, R.string.date_of_birth,
                p.dateOfBirth != null ? DateUtils.display(p.dateOfBirth) : getString(R.string.not_updated));
        binding.tvMemberSince.setText(getString(R.string.member_since, DateUtils.display(p.createdAt)));
        Glide.with(this).load(ApiClient.mediaUrl(p.avatarUrl)).signature(new ObjectKey(avatarVersion)).circleCrop()
                .placeholder(R.drawable.ic_account).error(R.drawable.ic_account).into(binding.ivAvatar);
    }

    private void editProfile() {
        if (current == null) return;
        FormDialog form = new FormDialog(requireContext());
        TextInputLayout name = form.field(R.string.full_name, InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_CAP_WORDS, current.fullName);
        TextInputLayout phone = form.field(R.string.phone, InputType.TYPE_CLASS_PHONE, current.phone);
        TextInputLayout dob = form.field(R.string.date_of_birth, InputType.TYPE_NULL, DateUtils.display(current.dateOfBirth));
        TextInputLayout password = form.field(R.string.current_password, FormDialog.PASSWORD, "");
        String[] dobValue = { current.dateOfBirth != null && current.dateOfBirth.length() >= 10 ? current.dateOfBirth.substring(0, 10) : null };
        EditText dobEdit = dob.getEditText();
        dobEdit.setFocusable(false);
        dobEdit.setOnClickListener(v -> pickBirthday(dobValue, dobEdit));
        form.show(R.string.edit_profile, getString(R.string.edit_profile_message), R.string.save, () -> {
            String fullName = FormDialog.text(name).trim();
            String pass = FormDialog.text(password);
            name.setError(fullName.length() < 2 ? getString(R.string.err_required) : null);
            password.setError(pass.isEmpty() ? getString(R.string.err_required) : null);
            if (fullName.length() < 2 || pass.isEmpty()) return;
            String phoneValue = FormDialog.text(phone).trim();
            AccountRequests.UpdateProfile request = new AccountRequests.UpdateProfile(fullName,
                    phoneValue.isEmpty() ? null : phoneValue, dobValue[0] == null ? null : dobValue[0] + "T00:00:00Z");
            SingleObserver.observe(getViewLifecycleOwner(), viewModel.update(pass, request), res -> {
                form.busy(res.isLoading());
                if (res.isError()) form.error(res.message);
                if (res.isSuccess()) {
                    form.dismiss();
                    UiUtils.toast(requireContext(), getString(R.string.profile_saved));
                    viewModel.load();
                }
            });
        });
    }

    private void pickBirthday(String[] value, EditText target) {
        MaterialDatePicker<Long> picker = MaterialDatePicker.Builder.datePicker()
                .setTitleText(R.string.date_of_birth)
                .setSelection(value[0] != null ? DateUtils.toUtcMillis(value[0]) : DateUtils.toUtcMillis("2000-01-01"))
                .setCalendarConstraints(new CalendarConstraints.Builder().setValidator(DateValidatorPointBackward.now()).build())
                .build();
        picker.addOnPositiveButtonClickListener(millis -> {
            value[0] = DateUtils.fromUtcMillis(millis);
            target.setText(DateUtils.display(value[0]));
        });
        picker.show(getChildFragmentManager(), "dob");
    }

    private void changePassword() {
        FormDialog form = new FormDialog(requireContext());
        TextInputLayout old = form.field(R.string.current_password, FormDialog.PASSWORD, "");
        TextInputLayout next = form.field(R.string.new_password, FormDialog.PASSWORD, "");
        TextInputLayout confirm = form.field(R.string.confirm_password, FormDialog.PASSWORD, "");
        form.show(R.string.change_password, getString(R.string.change_password_message), R.string.save, () -> {
            String oldValue = FormDialog.text(old);
            String nextValue = FormDialog.text(next);
            String problem = PasswordRules.problem(nextValue);
            boolean same = nextValue.equals(FormDialog.text(confirm));
            old.setError(oldValue.isEmpty() ? getString(R.string.err_required) : null);
            next.setError(problem);
            confirm.setError(same ? null : getString(R.string.err_password_mismatch));
            if (oldValue.isEmpty() || problem != null || !same) return;
            SingleObserver.observe(getViewLifecycleOwner(), viewModel.changePassword(oldValue, nextValue), res -> {
                form.busy(res.isLoading());
                if (res.isError()) form.error(res.message);
                if (res.isSuccess()) {
                    // Backend đã thu hồi mọi phiên -> đăng nhập lại.
                    form.dismiss();
                    UiUtils.toast(requireContext(), getString(R.string.password_changed));
                    SessionManager.get().clear();
                    LoginActivity.start(requireContext());
                }
            });
        });
    }

    private void uploadAvatar(Uri uri) {
        if (uri == null || binding == null) return;
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        try (InputStream in = requireContext().getContentResolver().openInputStream(uri)) {
            byte[] buffer = new byte[16 * 1024];
            int n;
            while ((n = in.read(buffer)) != -1 && out.size() <= MAX_AVATAR_BYTES) out.write(buffer, 0, n);
        } catch (Exception e) {
            UiUtils.toast(requireContext(), getString(R.string.err_read_image));
            return;
        }
        if (out.size() > MAX_AVATAR_BYTES) {
            UiUtils.toast(requireContext(), getString(R.string.err_avatar_too_large));
            return;
        }
        String mime = requireContext().getContentResolver().getType(uri);
        String ext = "image/png".equals(mime) ? ".png" : "image/webp".equals(mime) ? ".webp" : ".jpg";
        SingleObserver.observe(getViewLifecycleOwner(), viewModel.updateAvatar(out.toByteArray(), "avatar" + ext, mime), res -> {
            UiUtils.visible(binding.progress, res.isLoading());
            if (res.isError()) UiUtils.toast(requireContext(), res.message);
            if (res.isSuccess()) {
                avatarVersion = System.currentTimeMillis();
                viewModel.load();
            }
        });
    }

    private static void bindRow(ViewInfoRowBinding row, int icon, int label, String value) {
        row.ivIcon.setImageResource(icon);
        row.tvLabel.setText(label);
        row.tvValue.setText(value);
    }

    @Override
    public void onDestroyView() {
        super.onDestroyView();
        binding = null;
    }
}
