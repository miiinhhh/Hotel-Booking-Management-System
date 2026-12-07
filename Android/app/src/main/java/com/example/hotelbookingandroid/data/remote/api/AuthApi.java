package com.example.hotelbookingandroid.data.remote.api;

import com.example.hotelbookingandroid.core.network.ApiResponse;
import com.example.hotelbookingandroid.data.model.auth.AccountRequests;
import com.example.hotelbookingandroid.data.model.auth.CustomerNotification;
import java.util.List;
import okhttp3.MultipartBody;
import retrofit2.http.Multipart;
import retrofit2.http.Part;
import retrofit2.http.PUT;

import com.example.hotelbookingandroid.data.model.auth.AccountProfile;
import com.example.hotelbookingandroid.data.model.auth.AuthResponse;
import com.example.hotelbookingandroid.data.model.auth.LoginRequest;
import com.example.hotelbookingandroid.data.model.auth.RefreshTokenRequest;
import com.example.hotelbookingandroid.data.model.auth.RegisterRequest;

import retrofit2.Call;
import retrofit2.http.Body;
import retrofit2.http.GET;
import retrofit2.http.POST;
import retrofit2.http.Path;

/** AuthController + AccountController (phần khách hàng). */
public interface AuthApi {
    /** portal = "customer" | "staff" | "admin" (giống LoginPortal của web). */
    @POST("api/auth/{portal}/login")
    Call<AuthResponse> login(@Path("portal") String portal, @Body LoginRequest request);

    @POST("api/auth/register")
    Call<AuthResponse> register(@Body RegisterRequest request);

    @POST("api/auth/refresh")
    Call<AuthResponse> refresh(@Body RefreshTokenRequest request);

    @POST("api/auth/logout")
    Call<Void> logout(@Body RefreshTokenRequest request);

    @GET("api/me")
    Call<AccountProfile> me();

    @PUT("api/me")
    Call<AccountProfile> updateProfile(@Body AccountRequests.UpdateProfile request);

    @POST("api/me/reauthenticate")
    Call<Object> reauthenticate(@Body AccountRequests.Reauthenticate request);

    @POST("api/me/change-password")
    Call<Void> changePassword(@Body AccountRequests.ChangePassword request);

    @Multipart
    @PUT("api/me/avatar")
    Call<AccountProfile> updateAvatar(@Part MultipartBody.Part file);

    @POST("api/auth/otp/request")
    Call<AccountRequests.OtpChallenge> requestOtp(@Body AccountRequests.OtpRequest request);

    @POST("api/auth/reset-password")
    Call<Void> resetPassword(@Body AccountRequests.ResetPassword request);

    @GET("api/me/notifications")
    Call<ApiResponse<List<CustomerNotification>>> notifications();
}
