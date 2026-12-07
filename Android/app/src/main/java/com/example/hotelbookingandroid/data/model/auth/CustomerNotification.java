package com.example.hotelbookingandroid.data.model.auth;

/** GET /api/me/notifications — Backend trả loại sự kiện, app tự ghép câu chữ. */
public class CustomerNotification {
    public String id;
    public String type;
    /** "action" | "info" */
    public String severity;
    public String occurredAt;
    public boolean isRead;
    public Long bookingId;
    public String bookingCode;
    public String hotelName;
    public String detail;
    public Double amount;
    public String date;
}
