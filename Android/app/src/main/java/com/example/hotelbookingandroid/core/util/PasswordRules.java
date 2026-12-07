package com.example.hotelbookingandroid.core.util;

public final class PasswordRules {
    private PasswordRules() {}

    /** Khớp PasswordPolicy ở Backend: tối thiểu 8 ký tự, có chữ in hoa và ký tự đặc biệt. */
    public static String problem(String password) {
        if (password.length() < 8) return "Mật khẩu tối thiểu 8 ký tự";
        boolean upper = false, special = false;
        for (int i = 0; i < password.length(); i++) {
            char c = password.charAt(i);
            if (Character.isUpperCase(c)) upper = true;
            else if (!Character.isLetterOrDigit(c) && !Character.isWhitespace(c)) special = true;
        }
        if (!upper) return "Mật khẩu cần có ít nhất 1 chữ in hoa";
        if (!special) return "Mật khẩu cần có ít nhất 1 ký tự đặc biệt (VD ! @ # $)";
        return null;
    }
}
