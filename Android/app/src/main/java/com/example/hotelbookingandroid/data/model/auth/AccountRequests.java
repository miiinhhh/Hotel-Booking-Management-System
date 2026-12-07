package com.example.hotelbookingandroid.data.model.auth;

/** Body / phản hồi cho quên mật khẩu, đổi mật khẩu và sửa hồ sơ. */
public final class AccountRequests {
    private AccountRequests() {}

    /** POST /api/auth/otp/request */
    public static class OtpRequest {
        public final String destination;
        public final String channel = "Email";
        public final String purpose = "PasswordReset";
        public OtpRequest(String email) { this.destination = email; }
    }

    public static class OtpChallenge {
        public String challengeId;
        public String expiresAt;
    }

    /** POST /api/auth/reset-password */
    public static class ResetPassword {
        public final String challengeId;
        public final String code;
        public final String newPassword;
        public ResetPassword(String challengeId, String code, String newPassword) {
            this.challengeId = challengeId;
            this.code = code;
            this.newPassword = newPassword;
        }
    }

    /** POST /api/me/reauthenticate */
    public static class Reauthenticate {
        public final String password;
        public Reauthenticate(String password) { this.password = password; }
    }

    /** POST /api/me/change-password */
    public static class ChangePassword {
        public final String currentPassword;
        public final String newPassword;
        public ChangePassword(String currentPassword, String newPassword) {
            this.currentPassword = currentPassword;
            this.newPassword = newPassword;
        }
    }

    /** PUT /api/me — không gửi email nên email giữ nguyên. */
    public static class UpdateProfile {
        public final String fullName;
        public final String phone;
        public final String dateOfBirth;
        public UpdateProfile(String fullName, String phone, String dateOfBirth) {
            this.fullName = fullName;
            this.phone = phone;
            this.dateOfBirth = dateOfBirth;
        }
    }
}
