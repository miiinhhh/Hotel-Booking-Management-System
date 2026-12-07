package com.example.hotelbookingandroid.data.repository;

import androidx.lifecycle.MutableLiveData;
import androidx.lifecycle.Transformations;
import com.example.hotelbookingandroid.data.model.auth.AccountRequests;
import com.example.hotelbookingandroid.data.model.auth.CustomerNotification;
import java.util.List;
import okhttp3.MediaType;
import okhttp3.MultipartBody;
import okhttp3.RequestBody;

import androidx.lifecycle.LiveData;
import androidx.lifecycle.MediatorLiveData;

import com.example.hotelbookingandroid.core.network.ApiClient;
import com.example.hotelbookingandroid.core.network.CallExecutor;
import com.example.hotelbookingandroid.core.network.Resource;
import com.example.hotelbookingandroid.core.session.SessionManager;
import com.example.hotelbookingandroid.data.model.auth.AccountProfile;
import com.example.hotelbookingandroid.data.model.auth.AuthResponse;
import com.example.hotelbookingandroid.data.model.auth.LoginRequest;
import com.example.hotelbookingandroid.data.model.auth.RefreshTokenRequest;
import com.example.hotelbookingandroid.data.model.auth.RegisterRequest;
import com.example.hotelbookingandroid.data.remote.api.AuthApi;

import retrofit2.Call;
import retrofit2.Callback;
import retrofit2.Response;

public class AuthRepository {
    private final AuthApi api = ApiClient.create(AuthApi.class);
    private final SessionManager session = SessionManager.get();

    public static final String PORTAL_CUSTOMER = "customer";
    public static final String PORTAL_STAFF = "staff";
    public static final String PORTAL_ADMIN = "admin";

    public LiveData<Resource<AuthResponse>> login(String portal, String email, String password) {
        return saveOnSuccess(CallExecutor.raw(api.login(portal, new LoginRequest(email, password, true))));
    }

    public LiveData<Resource<AuthResponse>> register(RegisterRequest request) {
        return saveOnSuccess(CallExecutor.raw(api.register(request)));
    }

    public LiveData<Resource<AccountProfile>> profile() {
        return CallExecutor.raw(api.me());
    }

    /** Backend bắt buộc xác thực lại bằng mật khẩu trước khi sửa hồ sơ. */
    public LiveData<Resource<AccountProfile>> updateProfile(String password, AccountRequests.UpdateProfile request) {
        return Transformations.switchMap(CallExecutor.raw(api.reauthenticate(new AccountRequests.Reauthenticate(password))), res -> {
            if (res.isSuccess()) return CallExecutor.raw(api.updateProfile(request));
            Resource<AccountProfile> state = res.isError() ? Resource.<AccountProfile>error(res.message) : Resource.<AccountProfile>loading();
            return new MutableLiveData<>(state);
        });
    }

    public LiveData<Resource<Void>> changePassword(String current, String next) {
        return CallExecutor.raw(api.changePassword(new AccountRequests.ChangePassword(current, next)));
    }

    public LiveData<Resource<AccountProfile>> updateAvatar(byte[] bytes, String fileName, String mimeType) {
        MediaType type = MediaType.parse(mimeType != null ? mimeType : "image/jpeg");
        return CallExecutor.raw(api.updateAvatar(
                MultipartBody.Part.createFormData("file", fileName, RequestBody.create(bytes, type))));
    }

    public LiveData<Resource<AccountRequests.OtpChallenge>> requestPasswordOtp(String email) {
        return CallExecutor.raw(api.requestOtp(new AccountRequests.OtpRequest(email)));
    }

    public LiveData<Resource<Void>> resetPassword(String challengeId, String code, String password) {
        return CallExecutor.raw(api.resetPassword(new AccountRequests.ResetPassword(challengeId, code, password)));
    }

    public LiveData<Resource<List<CustomerNotification>>> notifications() {
        return CallExecutor.wrapped(api.notifications());
    }

    /** Thu hồi refresh token trên server (bỏ qua lỗi) rồi xóa phiên cục bộ. */
    public void logout() {
        String refresh = session.getRefreshToken();
        session.clear();
        if (refresh == null) return;
        api.logout(new RefreshTokenRequest(refresh)).enqueue(new Callback<Void>() {
            @Override public void onResponse(Call<Void> call, Response<Void> response) { }
            @Override public void onFailure(Call<Void> call, Throwable t) { }
        });
    }

    private LiveData<Resource<AuthResponse>> saveOnSuccess(LiveData<Resource<AuthResponse>> source) {
        MediatorLiveData<Resource<AuthResponse>> result = new MediatorLiveData<>();
        result.addSource(source, res -> {
            if (res.isSuccess() && res.data != null) session.save(res.data);
            result.setValue(res);
        });
        return result;
    }
}
