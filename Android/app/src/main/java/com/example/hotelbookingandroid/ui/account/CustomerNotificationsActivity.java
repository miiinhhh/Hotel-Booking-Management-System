package com.example.hotelbookingandroid.ui.account;

import android.graphics.Typeface;
import android.os.Bundle;

import androidx.appcompat.app.AppCompatActivity;
import androidx.recyclerview.widget.LinearLayoutManager;

import com.example.hotelbookingandroid.R;
import com.example.hotelbookingandroid.core.util.DateUtils;
import com.example.hotelbookingandroid.core.util.Formatters;
import com.example.hotelbookingandroid.core.util.UiUtils;
import com.example.hotelbookingandroid.data.model.auth.CustomerNotification;
import com.example.hotelbookingandroid.data.repository.AuthRepository;
import com.example.hotelbookingandroid.data.repository.PortalRepository;
import com.example.hotelbookingandroid.databinding.ActivityCustomerNotificationsBinding;
import com.example.hotelbookingandroid.databinding.ItemPortalRowBinding;
import com.example.hotelbookingandroid.ui.booking.detail.BookingDetailActivity;
import com.example.hotelbookingandroid.ui.common.BindingAdapter;
import com.example.hotelbookingandroid.ui.common.SingleObserver;
import com.example.hotelbookingandroid.ui.portal.PortalStyle;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/** Thông báo của khách: trạng thái đơn, thanh toán, hoàn tiền, đánh giá. Chạm để đánh dấu đã đọc và mở đơn. */
public class CustomerNotificationsActivity extends AppCompatActivity {
    private ActivityCustomerNotificationsBinding binding;
    private final AuthRepository repository = new AuthRepository();
    private final PortalRepository reads = new PortalRepository();
    private BindingAdapter<CustomerNotification, ItemPortalRowBinding> adapter;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        binding = ActivityCustomerNotificationsBinding.inflate(getLayoutInflater());
        setContentView(binding.getRoot());
        binding.toolbar.setNavigationOnClickListener(v -> finish());
        adapter = new BindingAdapter<>(ItemPortalRowBinding::inflate, this::bind);
        binding.recycler.setLayoutManager(new LinearLayoutManager(this));
        binding.recycler.setAdapter(adapter);
        binding.swipeRefresh.setOnRefreshListener(this::load);
        binding.btnReadAll.setOnClickListener(v -> markAllRead());
        load();
    }

    private void load() {
        SingleObserver.observe(this, repository.notifications(), res -> {
            binding.swipeRefresh.setRefreshing(res.isLoading());
            if (res.isError()) UiUtils.toast(this, res.message);
            if (res.isSuccess()) {
                adapter.submit(res.data);
                UiUtils.visible(binding.tvEmpty, adapter.items().isEmpty());
                refreshReadAll();
            }
        });
    }

    private void bind(ItemPortalRowBinding b, CustomerNotification n, int position) {
        String[] text = text(n);
        UiUtils.visible(b.tvAvatar, false);
        UiUtils.visible(b.ivAvatar, true);
        b.ivAvatar.setImageResource(R.drawable.ic_notifications);
        b.ivAvatar.setAlpha(n.isRead ? 0.5f : 1f);
        b.tvTitle.setText(text[0]);
        b.tvTitle.setTypeface(null, n.isRead ? Typeface.NORMAL : Typeface.BOLD);
        b.tvLine1.setText(text[1]);
        UiUtils.visible(b.tvLine2, true);
        b.tvLine2.setText(DateUtils.displayDateTime(n.occurredAt));
        UiUtils.visible(b.tvBadge, !n.isRead);
        b.tvBadge.setText(R.string.new_label);
        PortalStyle.severity(b.tvBadge, "action".equals(n.severity));
        b.getRoot().setOnClickListener(v -> {
            if (!n.isRead) {
                n.isRead = true;
                reads.markRead(Collections.singletonList(n.id));
                adapter.notifyDataSetChanged();
                refreshReadAll();
            }
            if (n.bookingId != null) BookingDetailActivity.start(this, n.bookingId);
        });
    }

    private void markAllRead() {
        List<String> keys = new ArrayList<>();
        for (CustomerNotification n : adapter.items()) if (!n.isRead) { keys.add(n.id); n.isRead = true; }
        reads.markRead(keys);
        adapter.notifyDataSetChanged();
        refreshReadAll();
    }

    private void refreshReadAll() {
        boolean unread = false;
        for (CustomerNotification n : adapter.items()) unread |= !n.isRead;
        UiUtils.visible(binding.btnReadAll, unread);
    }

    /** Trả về { tiêu đề, nội dung } — cùng câu chữ với web. */
    private static String[] text(CustomerNotification n) {
        String hotel = n.hotelName != null ? n.hotelName : "khách sạn";
        String code = n.bookingCode != null ? n.bookingCode : "";
        String amount = n.amount != null ? Formatters.vnd(n.amount) : null;
        String reason = n.detail != null && !n.detail.isEmpty() ? " Lý do: " + n.detail : "";
        switch (n.type) {
            case "PaymentDue": return new String[]{"Hoàn tất thanh toán để giữ phòng",
                    "Đơn " + code + " tại " + hotel + " đang được giữ chỗ trong thời gian ngắn." + (amount != null ? " Tiền cọc: " + amount + "." : "")};
            case "CheckInSoon": return new String[]{"Sắp đến ngày nhận phòng",
                    "Bạn nhận phòng tại " + hotel + " vào " + DateUtils.display(n.date) + "." + (amount != null ? " Còn phải thanh toán " + amount + " tại khách sạn." : "")};
            case "RefundPending": return new String[]{"Đang xử lý hoàn tiền", "Khách sạn đang hoàn tiền cho đơn " + code + " theo chính sách hủy."};
            case "Refunded": return new String[]{"Đã hoàn tiền", "Tiền hoàn cho đơn " + code + " đã được chuyển."};
            case "BookingConfirmed": return new String[]{"Đặt phòng đã được xác nhận", "Đơn " + code + " tại " + hotel + " đã được xác nhận."};
            case "CheckedIn": return new String[]{"Chào mừng bạn đến " + hotel, "Bạn đã nhận phòng cho đơn " + code + ". Chúc kỳ nghỉ vui vẻ!"};
            case "CheckedOut": return new String[]{"Đã trả phòng", "Cảm ơn bạn đã lưu trú tại " + hotel + "."};
            case "BookingCancelled": return new String[]{"Đơn đặt phòng đã bị hủy", "Đơn " + code + " tại " + hotel + " đã bị hủy." + reason};
            case "BookingExpired": return new String[]{"Đơn đã hết thời gian giữ chỗ", "Đơn " + code + " chưa được thanh toán kịp nên phòng đã được mở lại."};
            case "ReviewInvite": return new String[]{"Chia sẻ trải nghiệm của bạn", "Kỳ nghỉ tại " + hotel + " thế nào? Viết đánh giá để giúp những khách khác."};
            case "ReviewPublished": return new String[]{"Đánh giá đã được hiển thị", "Đánh giá của bạn về " + hotel + " đã hiển thị công khai."};
            case "ReviewHidden": return new String[]{"Đánh giá chưa được hiển thị", "Đánh giá của bạn về " + hotel + " chưa được hiển thị công khai. Bạn có thể chỉnh sửa và gửi lại." + reason};
            default: return new String[]{"Thông báo", "Đơn " + code + " có cập nhật mới."};
        }
    }
}
