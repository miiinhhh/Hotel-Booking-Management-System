using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HotelBooking.Application.Common;
using HotelBooking.Application.DTOs.Payment;
using HotelBooking.Application.Interfaces;
using HotelBooking.Domain.Entities;
using HotelBooking.Domain.Enums;
namespace HotelBooking.Application.Services;

public class VnPayService : IVnPayService
{
    private readonly IPaymentRepository _paymentRepository;
    private readonly IBookingRepository _bookingRepository;
    private readonly VnPaySettings _settings;
    private readonly HttpClient _httpClient;

    public VnPayService(
        IPaymentRepository paymentRepository,
        IBookingRepository bookingRepository,
        VnPaySettings settings,
        HttpClient? httpClient = null)
    {
        _paymentRepository = paymentRepository;
        _bookingRepository = bookingRepository;
        _settings = settings;
        _httpClient = httpClient ?? new HttpClient();
    }

    public async Task<VnPayPaymentResponse> CreatePaymentUrlAsync(
        CreateVnPayPaymentRequest request,
        long customerId,
        string clientIp,
        CancellationToken ct = default)
    {
        if (request.BookingId <= 0)
        {
            throw new ArgumentException("BookingId must be greater than 0.");
        }

        var booking = await _paymentRepository.GetBookingPaymentInfoAsync(request.BookingId);
        if (booking == null)
        {
            throw new KeyNotFoundException($"Booking with ID {request.BookingId} was not found.");
        }

        var bookingAccess = await _paymentRepository.GetBookingCustomerAccessInfoAsync(request.BookingId)
            ?? throw new KeyNotFoundException("Booking access info not found.");

        if (bookingAccess.CustomerId != customerId)
        {
            throw new UnauthorizedAccessException("You do not have permission to initiate payment for this booking.");
        }

        if (booking.BookingStatus.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Đơn đã bị hủy nên không thể thanh toán.");
        }

        if (booking.BookingStatus.Equals("Expired", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Đơn đã hết thời gian giữ phòng. Vui lòng đặt lại.");
        }

        // Đơn hết 15 phút giữ chỗ (kể cả khi worker chưa kịp quét) thì không mở thanh toán mới.
        var bookingDetails = await _bookingRepository.GetByIdWithDetailsAsync(request.BookingId);
        if (bookingDetails is { BookingStatus: BookingStatus.Pending, HoldExpiresAt: not null } && bookingDetails.HoldExpiresAt <= DateTime.UtcNow)
        {
            throw new InvalidOperationException("Đơn đã hết thời gian giữ phòng. Vui lòng đặt lại.");
        }

        var totalPaid = await _paymentRepository.GetTotalPaidAmountAsync(request.BookingId);
        var remainingAmount = booking.TotalAmount - totalPaid;

        if (remainingAmount <= 0)
        {
            throw new InvalidOperationException("This booking has already been fully paid.");
        }

        decimal amountToPay;
        if (request.PaymentTarget?.Equals("Full", StringComparison.OrdinalIgnoreCase) == true)
        {
            amountToPay = remainingAmount;
        }
        else
        {
            // Default: Pay deposit amount if defined, otherwise pay remaining amount
            amountToPay = booking.DepositAmount > 0
                ? Math.Min(booking.DepositAmount, remainingAmount)
                : remainingAmount;
        }

        if (amountToPay <= 0)
        {
            throw new InvalidOperationException("Calculated payment amount must be greater than 0.");
        }

        // Cancel previous orphan pending payments for this booking to prevent duplicate pending states
        await _paymentRepository.CancelPendingPaymentsForBookingAsync(booking.BookingId);

        // Generate unique transaction reference with project prefix to avoid collisions with other projects
        var txnRef = $"STAYLUXE_{booking.BookingId}_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";

        // Create pending payment transaction in database
        var payment = new Payment
        {
            BookingId = booking.BookingId,
            PaymentMethod = PaymentMethod.Deposit,
            PaymentType = PaymentType.Payment,
            Amount = amountToPay,
            Status = PaymentStatus.Pending,
            TransactionCode = txnRef,
            PaidAt = null,
            CreatedAt = DateTime.UtcNow
        };

        var paymentId = await _paymentRepository.CreateAsync(payment);

        // Build VNPay URL
        var vnpay = new VnPayLibrary();
        var now = DateTime.UtcNow.AddHours(7); // VN local time (UTC+7)

        vnpay.AddRequestData("vnp_Version", "2.1.0");
        vnpay.AddRequestData("vnp_Command", "pay");
        vnpay.AddRequestData("vnp_TmnCode", _settings.TmnCode);
        vnpay.AddRequestData("vnp_Amount", ((long)(amountToPay * 100)).ToString());
        vnpay.AddRequestData("vnp_CreateDate", now.ToString("yyyyMMddHHmmss"));
        // Link VNPay hết hạn cùng lúc với thời gian giữ phòng, tránh trả tiền cho đơn đã bị giải phóng.
        if (bookingDetails is { BookingStatus: BookingStatus.Pending, HoldExpiresAt: not null })
            vnpay.AddRequestData("vnp_ExpireDate", bookingDetails.HoldExpiresAt.Value.AddHours(7).ToString("yyyyMMddHHmmss"));
        vnpay.AddRequestData("vnp_CurrCode", "VND");
        vnpay.AddRequestData("vnp_IpAddr", string.IsNullOrWhiteSpace(clientIp) ? "127.0.0.1" : clientIp);
        vnpay.AddRequestData("vnp_Locale", "vn");
        vnpay.AddRequestData("vnp_OrderInfo", $"Thanh toan don {booking.BookingId} {txnRef}");
        vnpay.AddRequestData("vnp_OrderType", "hotel");
        vnpay.AddRequestData("vnp_ReturnUrl", _settings.ReturnUrl);
        vnpay.AddRequestData("vnp_TxnRef", txnRef);

        var paymentUrl = vnpay.CreateRequestUrl(_settings.BaseUrl, _settings.HashSecret);

        var bookingCode = bookingDetails?.BookingCode ?? $"BK{booking.BookingId}";

        return new VnPayPaymentResponse
        {
            PaymentId = paymentId,
            BookingId = booking.BookingId,
            BookingCode = bookingCode,
            TxnRef = txnRef,
            Amount = amountToPay,
            PaymentUrl = paymentUrl,
            CreatedAt = payment.CreatedAt
        };
    }

    public async Task<VnPayCallbackResultDto> ProcessReturnCallbackAsync(
        IDictionary<string, string> queryParams,
        CancellationToken ct = default)
    {
        var vnpay = new VnPayLibrary();
        foreach (var (key, value) in queryParams)
        {
            vnpay.AddResponseData(key, value);
        }

        var txnRef = vnpay.GetResponseData("vnp_TxnRef");
        var responseCode = vnpay.GetResponseData("vnp_ResponseCode");
        var transactionNo = vnpay.GetResponseData("vnp_TransactionNo");
        var rawAmount = vnpay.GetResponseData("vnp_Amount");

        decimal amount = 0m;
        if (long.TryParse(rawAmount, out var parsedAmount))
        {
            amount = parsedAmount / 100m;
        }

        var vnpSecureHash = vnpay.GetResponseData("vnp_SecureHash");
        if (string.IsNullOrWhiteSpace(vnpSecureHash) ||
            !vnpay.ValidateSignature(vnpSecureHash, _settings.HashSecret))
        {
            var paymentOnInvalid = !string.IsNullOrWhiteSpace(txnRef)
                ? await _paymentRepository.GetByTransactionCodeAsync(txnRef)
                : null;
            var bookingOnInvalid = paymentOnInvalid != null
                ? await _bookingRepository.GetByIdAsync(paymentOnInvalid.BookingId)
                : null;

            return new VnPayCallbackResultDto
            {
                Success = false,
                BookingId = paymentOnInvalid?.BookingId ?? 0,
                BookingCode = bookingOnInvalid?.BookingCode ?? "",
                TxnRef = txnRef,
                TransactionNo = transactionNo,
                Amount = amount,
                Message = "Chữ ký số bảo mật không hợp lệ (Invalid Checksum).",
                Status = "InvalidSignature"
            };
        }

        var payment = await _paymentRepository.GetByTransactionCodeAsync(txnRef);
        if (payment == null)
        {
            return new VnPayCallbackResultDto
            {
                Success = false,
                TxnRef = txnRef,
                TransactionNo = transactionNo,
                Amount = amount,
                Message = "Giao dịch không tồn tại trên hệ thống.",
                Status = "NotFound"
            };
        }

        // Chữ ký đã hợp lệ + mã 00 = tiền đã bị trừ → ghi nhận và xử lý đơn. Gọi lại nhiều lần vẫn an toàn.
        if (responseCode == "00" || payment.Status == PaymentStatus.Paid)
        {
            await SettlePaidAsync(payment);
            var settled = await BuildPaidResultAsync(payment, txnRef);
            settled.TransactionNo = transactionNo;
            return settled;
        }

        var bookingCode = (await _bookingRepository.GetByIdWithDetailsAsync(payment.BookingId))?.BookingCode ?? $"BK{payment.BookingId}";
        {
            await _paymentRepository.UpdateStatusIfPendingAsync(payment.PaymentId, PaymentStatus.Failed.ToString(), null);

            return new VnPayCallbackResultDto
            {
                Success = false,
                BookingId = payment.BookingId,
                BookingCode = bookingCode,
                TxnRef = txnRef,
                TransactionNo = transactionNo,
                Amount = payment.Amount,
                Status = "Failed",
                Message = $"Thanh toán không thành công hoặc bị hủy bỏ (Mã phản hồi: {responseCode})."
            };
        }
    }

    public async Task<VnPayIpnResponse> ProcessIpnAsync(
        IDictionary<string, string> queryParams,
        CancellationToken ct = default)
    {
        var vnpay = new VnPayLibrary();
        foreach (var (key, value) in queryParams)
        {
            vnpay.AddResponseData(key, value);
        }

        var txnRef = vnpay.GetResponseData("vnp_TxnRef");
        var responseCode = vnpay.GetResponseData("vnp_ResponseCode");
        var transactionNo = vnpay.GetResponseData("vnp_TransactionNo");
        var rawAmount = vnpay.GetResponseData("vnp_Amount");

        decimal amount = 0m;
        if (long.TryParse(rawAmount, out var parsedAmount))
        {
            amount = parsedAmount / 100m;
        }

        var vnpSecureHash = vnpay.GetResponseData("vnp_SecureHash");
        if (string.IsNullOrWhiteSpace(vnpSecureHash) ||
            !vnpay.ValidateSignature(vnpSecureHash, _settings.HashSecret))
        {
            return VnPayIpnResponse.InvalidChecksum();
        }

        var payment = await _paymentRepository.GetByTransactionCodeAsync(txnRef);
        if (payment == null)
        {
            return VnPayIpnResponse.OrderNotFound();
        }

        if (long.TryParse(rawAmount, out var ipnParsedAmount))
        {
            var expectedVnpAmount = (long)(payment.Amount * 100);
            if (ipnParsedAmount != expectedVnpAmount)
            {
                return VnPayIpnResponse.InvalidAmount();
            }
        }

        // Idempotency check: Already confirmed
        if (payment.Status == PaymentStatus.Paid)
        {
            return VnPayIpnResponse.OrderAlreadyConfirmed();
        }

        if (responseCode == "00")
        {
            await SettlePaidAsync(payment);
            return VnPayIpnResponse.Success();
        }
        else
        {
            await _paymentRepository.UpdateStatusIfPendingAsync(payment.PaymentId, PaymentStatus.Failed.ToString(), null);
            return VnPayIpnResponse.Success();
        }
    }

    public async Task<VnPayCallbackResultDto?> GetPaymentStatusByTxnRefAsync(
        string txnRef,
        long currentUserId,
        bool isAdmin,
        bool isStaff,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(txnRef))
        {
            return null;
        }

        var payment = await _paymentRepository.GetByTransactionCodeAsync(txnRef);
        if (payment == null)
        {
            return null;
        }

        if (!isAdmin && !isStaff)
        {
            var bookingAccess = await _paymentRepository.GetBookingCustomerAccessInfoAsync(payment.BookingId);
            if (bookingAccess != null && bookingAccess.CustomerId != currentUserId)
            {
                throw new UnauthorizedAccessException("You do not have permission to view this payment transaction.");
            }
        }

        if (payment.Status == PaymentStatus.Paid) return await BuildPaidResultAsync(payment, payment.TransactionCode ?? txnRef);

        var bookingDetails = await _bookingRepository.GetByIdAsync(payment.BookingId);
        var bookingCode = bookingDetails?.BookingCode ?? $"BK{payment.BookingId}";

        return new VnPayCallbackResultDto
        {
            Success = payment.Status == PaymentStatus.Paid,
            BookingId = payment.BookingId,
            BookingCode = bookingCode,
            TxnRef = payment.TransactionCode ?? txnRef,
            TransactionNo = null,
            Amount = payment.Amount,
            Status = payment.Status.ToString(),
            PaidAt = payment.PaidAt,
            Message = payment.Status == PaymentStatus.Paid
                ? "Thanh toán thành công."
                : (payment.Status == PaymentStatus.Pending ? "Giao dịch đang chờ thanh toán." : "Giao dịch thất bại.")
        };
    }

    public async Task<VnPayRefundResultDto> RefundTransactionAsync(
        long bookingId,
        string createBy = "System",
        string clientIp = "127.0.0.1",
        CancellationToken ct = default)
    {
        if (bookingId <= 0)
        {
            return new VnPayRefundResultDto
            {
                Success = false,
                ResponseCode = "01",
                Message = "BookingId khong hop le.",
                BookingId = bookingId
            };
        }

        var payments = (await _paymentRepository.GetByBookingIdAsync(bookingId))?.ToList()
            ?? new List<Payment>();

        var originalPayment = payments.FirstOrDefault(p =>
            p.PaymentType == PaymentType.Payment &&
            p.Status == PaymentStatus.Paid);

        if (originalPayment == null || string.IsNullOrWhiteSpace(originalPayment.TransactionCode))
        {
            return new VnPayRefundResultDto
            {
                Success = false,
                ResponseCode = "01",
                Message = "Khong tim thay giao dich thanh toan truc tuyen thanh cong cua don de hoan tien.",
                BookingId = bookingId
            };
        }

        var refundPayment = payments.FirstOrDefault(p =>
            p.PaymentType == PaymentType.Refund &&
            p.Status == PaymentStatus.RefundPending)
            ?? payments.FirstOrDefault(p => p.PaymentType == PaymentType.Refund);

        if (refundPayment == null)
        {
            return new VnPayRefundResultDto
            {
                Success = false,
                ResponseCode = "01",
                Message = "Khong tim thay ban ghi hoan tien (Refund) cho don nay.",
                BookingId = bookingId,
                TxnRef = originalPayment.TransactionCode
            };
        }

        if (refundPayment.Status == PaymentStatus.Refunded)
        {
            return new VnPayRefundResultDto
            {
                Success = true,
                ResponseCode = "00",
                Message = "Giao dich da duoc hoan tien thanh cong truoc do.",
                BookingId = bookingId,
                TxnRef = originalPayment.TransactionCode,
                RefundAmount = refundPayment.Amount,
                RefundedAt = refundPayment.PaidAt
            };
        }

        var transactionType = refundPayment.Amount >= originalPayment.Amount ? "02" : "03"; // 02: Full, 03: Partial
        var requestId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        var version = "2.1.0";
        var command = "refund";
        var tmnCode = _settings.TmnCode;
        var originalTxnRef = originalPayment.TransactionCode;
        var amountInCents = (long)(refundPayment.Amount * 100);
        var amountStr = amountInCents.ToString();
        var orderInfo = $"Hoan tien don dat phong {bookingId} {originalTxnRef}";
        var transactionNo = "0";
        var originalTxnDate = (originalPayment.PaidAt ?? originalPayment.CreatedAt).AddHours(7).ToString("yyyyMMddHHmmss");
        var createDate = DateTime.UtcNow.AddHours(7).ToString("yyyyMMddHHmmss");
        var ipAddr = string.IsNullOrWhiteSpace(clientIp) ? "127.0.0.1" : clientIp;

        // Chuoi ky checksum Merchant WebAPI VNPay chuan:
        // vnp_RequestId|vnp_Version|vnp_Command|vnp_TmnCode|vnp_TransactionType|vnp_TxnRef|vnp_Amount|vnp_TransactionNo|vnp_TransactionDate|vnp_CreateBy|vnp_CreateDate|vnp_IpAddr|vnp_OrderInfo
        var hashRaw = $"{requestId}|{version}|{command}|{tmnCode}|{transactionType}|{originalTxnRef}|{amountStr}|{transactionNo}|{originalTxnDate}|{createBy}|{createDate}|{ipAddr}|{orderInfo}";
        var secureHash = VnPayLibrary.HmacSha512(_settings.HashSecret, hashRaw);

        var requestPayload = new Dictionary<string, object>
        {
            ["vnp_RequestId"] = requestId,
            ["vnp_Version"] = version,
            ["vnp_Command"] = command,
            ["vnp_TmnCode"] = tmnCode,
            ["vnp_TransactionType"] = transactionType,
            ["vnp_TxnRef"] = originalTxnRef,
            ["vnp_Amount"] = amountInCents,
            ["vnp_OrderInfo"] = orderInfo,
            ["vnp_TransactionNo"] = 0,
            ["vnp_TransactionDate"] = originalTxnDate,
            ["vnp_CreateBy"] = createBy,
            ["vnp_CreateDate"] = createDate,
            ["vnp_IpAddr"] = ipAddr,
            ["vnp_SecureHash"] = secureHash
        };

        try
        {
            var httpClient = _httpClient;
            var jsonString = JsonSerializer.Serialize(requestPayload);
            using var httpContent = JsonContent.Create(requestPayload);

            var apiUrl = !string.IsNullOrWhiteSpace(_settings.ApiUrl)
                ? _settings.ApiUrl
                : "https://sandbox.vnpayment.vn/merchant_webapi/api/transaction";

            var response = await httpClient.PostAsync(apiUrl, httpContent, ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;
            var responseCode = root.TryGetProperty("vnp_ResponseCode", out var rc) ? rc.GetString() ?? "" : "";
            var responseMessage = root.TryGetProperty("vnp_Message", out var rm) ? rm.GetString() ?? "" : "";
            var vnpTransactionNo = root.TryGetProperty("vnp_TransactionNo", out var tn) ? tn.GetString() : null;

            if (responseCode == "00")
            {
                var refundedAt = DateTime.UtcNow;
                await _paymentRepository.UpdateStatusAsync(refundPayment.PaymentId, PaymentStatus.Refunded.ToString(), refundedAt);

                var booking = await _bookingRepository.GetByIdAsync(bookingId);
                if (booking != null)
                {
                    booking.PaymentStatus = "Refunded";
                    booking.UpdatedAt = refundedAt;
                    await _bookingRepository.UpdateAsync(booking);
                    await _bookingRepository.SaveChangesAsync();
                }

                return new VnPayRefundResultDto
                {
                    Success = true,
                    ResponseCode = responseCode,
                    Message = "Hoan tien qua VNPay thanh cong: " + responseMessage,
                    BookingId = bookingId,
                    TxnRef = originalTxnRef,
                    RefundAmount = refundPayment.Amount,
                    VnPayTransactionNo = vnpTransactionNo,
                    RefundedAt = refundedAt
                };
            }
            else
            {
                return new VnPayRefundResultDto
                {
                    Success = false,
                    ResponseCode = responseCode,
                    Message = $"VNPay tu choi hoan tien (Ma loi {responseCode}): {responseMessage}",
                    BookingId = bookingId,
                    TxnRef = originalTxnRef,
                    RefundAmount = refundPayment.Amount,
                    VnPayTransactionNo = vnpTransactionNo
                };
            }
        }
        catch (Exception ex)
        {
            return new VnPayRefundResultDto
            {
                Success = false,
                ResponseCode = "99",
                Message = "Loi ngoai le khi goi cong hoan tien VNPay: " + ex.Message,
                BookingId = bookingId,
                TxnRef = originalTxnRef,
                RefundAmount = refundPayment.Amount
            };
        }
    }

    /// <summary>
    /// Ghi nhận tiền VNPay đã trừ (giao dịch có thể đã bị đánh dấu Failed vì khách mở lần thanh toán mới) rồi xử lý đơn.
    /// </summary>
    private async Task SettlePaidAsync(Payment payment)
    {
        var paidAt = DateTime.UtcNow;
        var newlyPaid = payment.Status != PaymentStatus.Paid
            && await _paymentRepository.MarkPaidByGatewayAsync(payment.PaymentId, paidAt);

        var totalPaid = await _paymentRepository.GetTotalPaidAmountAsync(payment.BookingId);
        if (newlyPaid)
        {
            payment.PaidAt = paidAt;
            var info = await _paymentRepository.GetBookingPaymentInfoAsync(payment.BookingId);
            if (info != null)
                await _paymentRepository.UpdateBookingPaymentSummaryAsync(payment.BookingId, totalPaid, info.TotalAmount);
        }
        // Luôn kiểm tra lại: lần trước có thể đã ghi Paid nhưng lỗi giữa chừng trước khi xử lý đơn.
        await ResolveLatePaymentAsync(payment, totalPaid, newlyPaid);
    }

    /// <summary>Kết quả trả cho khách sau khi tiền đã trừ: phân biệt đặt được phòng và phải hoàn tiền.</summary>
    private async Task<VnPayCallbackResultDto> BuildPaidResultAsync(Payment payment, string txnRef)
    {
        var booking = await _bookingRepository.GetByIdWithDetailsAsync(payment.BookingId);
        var refunding = booking is { BookingStatus: BookingStatus.Cancelled, PaymentStatus: "RefundPending" };
        return new VnPayCallbackResultDto
        {
            Success = !refunding,
            BookingId = payment.BookingId,
            BookingCode = booking?.BookingCode ?? $"BK{payment.BookingId}",
            TxnRef = txnRef,
            Amount = payment.Amount,
            Status = refunding ? "RefundPending" : "Paid",
            PaidAt = payment.PaidAt,
            Message = refunding
                ? $"Đã nhận {MoneyText.Vnd(payment.Amount)} VNĐ nhưng đơn không còn giữ được phòng. Khách sạn đang xử lý hoàn tiền cho bạn."
                : "Thanh toán thành công."
        };
    }

    /// <summary>
    /// Tiền VNPay về khi đơn không còn giữ phòng:
    ///  - Hết hạn, còn phòng (phòng cũ hoặc phòng khác cùng hạng) → khôi phục đơn sang Confirmed.
    ///  - Hết hạn, hết phòng → hủy đơn, chờ hoàn toàn bộ số đã trả.
    ///  - Khách đã hủy đơn trong lúc thanh toán → chờ hoàn khoản vừa trả.
    /// </summary>
    private async Task ResolveLatePaymentAsync(Payment payment, decimal totalPaid, bool newlyPaid)
    {
        if (totalPaid <= 0m) return;
        var bookingId = payment.BookingId;
        // AsNoTracking: không được nạp bản tracked của cùng đơn trước bước giữ phòng (EF sẽ báo trùng khóa).
        var booking = await _bookingRepository.GetByIdWithDetailsAsync(bookingId);
        if (booking == null) return;

        var now = DateTime.UtcNow;
        var oldStatus = booking.BookingStatus;
        var lapsed = oldStatus == BookingStatus.Expired
            || (oldStatus == BookingStatus.Pending && booking.HoldExpiresAt != null && booking.HoldExpiresAt <= now);
        var cancelled = oldStatus == BookingStatus.Cancelled && newlyPaid;
        if (!lapsed && !cancelled) return;

        if (lapsed && await TryRestoreAsync(booking, oldStatus, now)) return;

        var refund = cancelled ? payment.Amount : totalPaid;
        var reason = cancelled
            ? "Thanh toán VNPay về sau khi đơn đã hủy."
            : "Thanh toán về sau khi hết hạn giữ chỗ và hạng phòng không còn phòng trống.";
        var tracked = await _bookingRepository.GetByIdAsync(bookingId);
        if (tracked == null) return;
        tracked.BookingStatus = BookingStatus.Cancelled;
        tracked.PaymentStatus = "RefundPending";
        tracked.CancelledAt ??= now;
        tracked.CancellationReason ??= reason;
        tracked.UpdatedAt = now;
        await _bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = bookingId,
            OldStatus = oldStatus.ToString(),
            NewStatus = BookingStatus.Cancelled.ToString(),
            ChangedByUserId = null,
            ChangedAt = now,
            Note = $"{reason} Chờ hoàn {MoneyText.Vnd(refund)} VNĐ cho khách."
        });
        var existing = await _paymentRepository.GetByBookingIdAsync(bookingId);
        if (existing == null || !existing.Any(p => p.PaymentType == PaymentType.Refund && p.Status == PaymentStatus.RefundPending))
        {
            await _paymentRepository.CreateAsync(new Payment
            {
                BookingId = bookingId,
                PaymentMethod = PaymentMethod.Deposit,
                PaymentType = PaymentType.Refund,
                Amount = refund,
                Status = PaymentStatus.RefundPending,
                TransactionCode = $"REFUND-{tracked.BookingCode}-{now:yyyyMMddHHmmss}",
                PaidAt = null,
                CreatedAt = now
            });
        }
        await _bookingRepository.SaveChangesAsync();
    }

    /// <summary>Giữ lại phòng cho đơn hết hạn; phòng cũ đã có người thì chuyển sang phòng trống cùng hạng.</summary>
    private async Task<bool> TryRestoreAsync(Booking booking, BookingStatus oldStatus, DateTime now)
    {
        booking.BookingStatus = BookingStatus.Confirmed;
        booking.HoldExpiresAt = null;
        booking.UpdatedAt = now;

        var restored = await _bookingRepository.TrySaveReservedAsync(booking);
        if (!restored)
        {
            foreach (var detail in booking.BookingDetails)
            {
                if (!await _bookingRepository.IsRoomBookedAsync(detail.RoomId, booking.CheckInDate, booking.CheckOutDate, booking.BookingId)) continue;
                var used = booking.BookingDetails.Select(d => d.RoomId).ToList();
                var other = await _bookingRepository.FindAlternativeRoomAsync(detail.RoomId, booking.CheckInDate, booking.CheckOutDate, used);
                if (other == null) return false;
                detail.RoomId = other.Value;
            }
            restored = await _bookingRepository.TrySaveReservedAsync(booking);
        }
        if (!restored) return false;

        await _bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.BookingId,
            OldStatus = oldStatus.ToString(),
            NewStatus = BookingStatus.Confirmed.ToString(),
            ChangedByUserId = null,
            ChangedAt = now,
            Note = "Thanh toán VNPay về sau khi hết hạn giữ chỗ — hạng phòng vẫn còn trống nên đơn được khôi phục và xác nhận."
        });
        await _bookingRepository.SaveChangesAsync();
        return true;
    }
}
