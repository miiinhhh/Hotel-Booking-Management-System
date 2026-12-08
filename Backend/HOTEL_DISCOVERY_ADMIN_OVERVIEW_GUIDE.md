# Hướng dẫn và luồng code: Hotel Discovery & Admin Overview

Tài liệu mô tả source hiện có trên nhánh `feature/hotel-management`. Phạm vi gồm tìm kiếm khách sạn, tiện ích/ảnh, yêu thích và tổng quan báo cáo Admin. Không bao gồm thay đổi schema/database. Các mô tả về kiểm thử là kết quả ghi nhận trong `THUAN_PROGRESS.md` ngày 15/11/2026, không phải lần chạy mới.

## 1. Sơ đồ luồng tổng quát

```text
Dashboard / Search / Detail / Admin
        │
        ├─ Frontend/src/services/discoveryApi.ts
        │       ├─ URL + query + Bearer token
        │       ├─ DTO → model UI (toHotel / toHotelDetail)
        │       └─ lỗi HTTP → ApiError
        │
        ▼
ASP.NET API Controller
        │  binding query/body, permission, lấy actor từ JWT
        ▼
Application Service
        │  kiểm tra dữ liệu, quyền và quy tắc nghiệp vụ
        ▼
DiscoveryRepository / PropertyContentRepository / RoomInventoryRepository
        │
        ├─ HotelDbContext: khách sạn, khu vực
        ├─ HotelBookingDbContext: phòng, booking, payment, lock
        └─ HotelBookingDbContext content: ảnh, tiện ích, wishlist, policy
```

## 2. Hotel Discovery: tìm kiếm khách sạn/phòng

### 2.1 Luồng người dùng

1. Tại Dashboard, người dùng nhập khu vực/tên khách sạn, ngày đến/đi, người lớn, trẻ em và số phòng ở `Frontend/src/pages/dashboard/components/SearchCard.tsx`.
2. Dashboard truyền lựa chọn sang trang Search. Search giữ lựa chọn trong state, khởi tạo bộ lọc giá, loại phòng, tiện ích, sắp xếp và trang hiện tại.
3. `Frontend/src/pages/search/SearchPage.tsx` tải danh sách tiện ích cho dropdown, rồi gọi lại tìm kiếm mỗi khi lựa chọn, filter, trang hoặc nút thử lại thay đổi. Request cũ được huỷ bằng `AbortController`, tránh response cũ ghi đè kết quả mới.
4. `discoveryApi.search` tạo query cho `GET /api/discovery/hotels`, gửi bearer token nếu có, và chuyển lỗi HTTP thành `ApiError`.
5. `DiscoveryController.Search` bind query thành `HotelDiscoveryRequest`; `DiscoveryService.Validate` xác nhận input trước khi gọi repository.
6. `DiscoveryRepository.SearchAsync` lọc hotel active theo khu vực, rồi lấy khả dụng từ `RoomInventoryRepository`. Bộ lọc tên loại phòng và giá áp trên các loại phòng còn phòng. Các phòng được nhóm theo cùng Hotel + RoomType; chỉ nhận nhóm có đủ số phòng yêu cầu và sức chứa. Tiện ích lọc trên tiện ích khách sạn đang active.
7. Mỗi khách sạn xuất hiện một lần, dùng loại phòng khả dụng rẻ nhất làm giá tham khảo; ảnh chính lấy từ gallery. Sắp xếp ổn định theo giá tăng/giảm hoặc tên, sau đó mới phân trang.
8. API trả `items`, `totalCount`, `page`, `pageSize`, `totalPages` và thông báo nếu rỗng. FE chuyển DTO bằng `toHotel`, hiển thị loading, lỗi, rỗng hoặc danh sách tương ứng.

### 2.2 Điều kiện khả dụng và giới hạn giá

- Stay là khoảng nửa mở `[checkIn, checkOut)`: đêm checkout không tính là đêm lưu trú.
- Check-in không trước ngày hiện tại theo múi giờ `Asia/Bangkok`; check-out phải sau check-in; tối đa 90 đêm.
- Người lớn: 1–100; trẻ em: 0–100; số phòng: 1–20 (data annotations trên request).
- Các phòng đáp ứng yêu cầu phải cùng một loại phòng trong cùng khách sạn; capacity × số phòng phải đủ tổng người lớn + trẻ em.
- Inventory loại trừ phòng không active/không sẵn sàng, booking đang chiếm ngày và lock còn hiệu lực theo quy tắc ở `RoomInventoryRepository`.
- `pricePerNight` trong Discovery lấy từ `RoomType.BasePrice`, là giá tham khảo. Giá cuối và tồn kho phải được luồng Pricing/Booking hiện có xác nhận khi đặt.
- Query kiểm tra `MinPrice <= MaxPrice`, sort chỉ chấp nhận `price_asc`, `price_desc`, `name`; page/pageSize được kiểm tra ở DTO/service.
- Lọc tiện ích ở kết quả tìm kiếm hiện là tiện ích gắn với khách sạn; tiện ích riêng phòng được thể hiện ở chi tiết.

### 2.3 Chi tiết khách sạn, ảnh và tiện ích

Khi chọn card, App gọi callback chọn khách sạn, mở Hotel Detail và gọi `GET /api/discovery/hotels/{hotelId}` với ngày/khách/phòng đã chọn. `DiscoveryService.DetailAsync` dùng chung kiểm tra input tìm kiếm. Repository xác nhận khách sạn active, lấy phòng khả dụng trong kỳ, ảnh chính và tiện ích từng phòng, tiện ích khách sạn, gallery theo thứ tự, giờ check-in/out, mô tả và policy. API trả một DTO chi tiết; `toHotelDetail` chuyển thành model giao diện.

`mediaUrl` giữ URL ảnh ngoài như cũ, ghép API base URL cho `/api/...`, và dùng `/room-placeholder.svg` khi không có URL. Ảnh gallery sắp xếp ảnh chính lên trước phía UI. Rating lấy riêng từ `GET /api/hotels/{id}/rating` (module review có sẵn); không tự giả lập điểm khi chưa có đánh giá.

### 2.4 Admin quản lý tiện ích và gallery ảnh

Trang `Frontend/src/pages/admin/pages/AdminContent.tsx` quản lý scope khách sạn hoặc scope phòng. Khi đổi hotel, FE nạp phòng + danh sách tiện ích; khi đổi scope, FE nạp tiện ích đã gắn và gallery ảnh. Sau mutation, trang refresh lại dữ liệu server làm nguồn chuẩn.

**Tiện ích**

- Danh sách công khai: `GET /api/amenities`.
- Admin tạo/sửa/vô hiệu hóa: `POST`, `PUT /api/amenities/{id}`, `DELETE /api/amenities/{id}`; yêu cầu `ContentManage` và service kiểm tra Admin.
- Gắn/bỏ tiện ích cho hotel hoặc room: `PUT/DELETE /api/hotels/{hotelId}/amenities/{amenityId}` hoặc `/api/hotels/{hotelId}/rooms/{roomId}/amenities/{amenityId}`.
- Service dùng domain entity để chuẩn hóa/kiểm tra tên, chặn trùng tên, không gắn tiện ích đã inactive. Xóa là deactivate để giữ liên kết/lịch sử.

**Ảnh**

- Đọc gallery: `GET /api/hotels/{hotelId}/images` hoặc route có `/rooms/{roomId}/images`.
- Upload `multipart/form-data`: `POST` cùng route; backend kiểm tra quyền/scope, metadata alt text tối đa 255, storage xác thực nội dung ảnh, lưu file rồi lưu metadata. Gallery giới hạn 100 ảnh; ảnh đầu tiên tự thành ảnh chính nếu chưa có ảnh chính. Khi DB không lưu được metadata, file vừa tạo được dọn.
- Đặt ảnh chính: `PUT .../{imageId}/primary`; transaction bảo đảm chỉ có một ảnh chính.
- Sắp xếp: `PUT .../order`, gửi danh sách ID duy nhất chứa đủ đúng ảnh trong gallery; server gán thứ tự 0..N-1.
- Xóa: `DELETE .../{imageId}`; metadata được xóa, file được đưa vào hàng đợi dọn bền vững; nếu ảnh chính bị xóa, ảnh còn lại đầu tiên được chọn.
- Lấy bytes ảnh nội bộ: `GET .../{imageId}/content`; URL ảnh cũ không có storage key tiếp tục dùng URL gốc.

## 3. Wishlist / yêu thích

`useHotelWishlist` chỉ đọc wishlist khi phiên hiện tại có quyền `wishlist.self.manage`. API là `GET /api/me/wishlist`, `PUT /api/me/wishlist/{hotelId}` để lưu và `DELETE` để bỏ. Backend lấy `UserId` từ claim `NameIdentifier`, không tin UserId do FE gửi. Khi đổi tài khoản hoặc unmount, request cũ bị huỷ/đánh dấu generation cũ để không cập nhật nhầm state. Sau ghi thành công, hook đọc lại wishlist canonical từ server. Danh sách wishlist không hứa khả dụng hay giá; cần quay lại search với ngày để xác nhận.

## 4. Admin Overview: bộ lọc, KPI, biểu đồ, CSV

### 4.1 Frontend flow

1. `Frontend/src/pages/admin/pages/AdminOverview.tsx` khởi tạo khoảng ngày mặc định từ 6 ngày trước đến ngày mai (ngày `to` loại trừ), và tải tất cả hotel qua các trang `GET /api/hotels?pageNumber=...&pageSize=100` để làm dropdown.
2. Khi `from`, `to` hoặc `hotelId` đổi, FE huỷ request báo cáo cũ, xóa report cũ, hiện loading rồi gọi `GET /api/admin/reports/overview?from=...&to=...&hotelId=...`.
3. Khi thành công, FE hiển thị thu tiền ròng, công suất, số booking tạo mới, tỷ lệ hủy, biểu đồ `BusinessCharts` và bảng theo ngày. Chart gom dữ liệu theo ngày/tuần/tháng ở phía giao diện; bảng/CSV vẫn theo ngày.
4. Khi lỗi, hiện thông báo lỗi, không giữ số liệu cũ như thể là kết quả filter mới; nút export bị disable nếu không có report hoặc đang tải.
5. Xuất CSV gọi `GET /api/admin/reports/export` với đúng filter; server tính report cùng service như overview rồi trả file UTF-8 `hotel-report-from-to.csv`. FE nhận blob và kích hoạt tải xuống.
6. Phần cuối trang (khi chọn hotel) có thể cập nhật policy hiển thị qua `PUT /api/hotels/{id}/policy`; backend yêu cầu `PoliciesManage`, giới hạn 2.000 ký tự. Đây là thông tin công bố cho khách, không đổi công thức phí/hoàn của module Payment.

### 4.2 Backend report flow

1. `DiscoveryController.Overview/Export` yêu cầu `ReportsView`; `DiscoveryService.ReportAsync` gọi `IContentAccess.EnsureAdminAsync` và xác nhận khoảng `[From, To)` từ 1 đến 366 ngày, HotelId nếu truyền phải dương.
2. `DiscoveryRepository.ReportAsync` xác nhận hotel tồn tại khi lọc một hotel. Phạm vi booking/payment lấy từ booking có booking detail thuộc phòng của hotel đã chọn; không lọc hotel thì dùng toàn hệ thống.
3. Danh sách nguồn phòng khả dụng chỉ gồm room, room type, area, hotel active và trạng thái phòng không Inactive/Maintenance, đúng liên kết hotel/area/type.
4. Lấy booking theo `CreatedAt` trong `[from 00:00, to 00:00)`; lấy payment thành công và refund thành công theo `PaidAt`. Payment cộng dương, Refund trừ âm, tránh nhân tiền theo số booking detail/phòng.
5. Đêm lưu trú lấy từ booking `Confirmed`, `CheckedIn`, `CheckedOut`, `Completed` và giao với kỳ báo cáo. Pending không tính là đêm đã bán.
6. Lấy emergency lock chưa release giao với kỳ. `BusinessReportCalculator` lặp từng ngày: đếm mỗi RoomId tối đa một lần/ngày; nếu phòng đã có stay, lock không xóa stay lịch sử; nếu chưa occupied thì lock làm giảm available room-night.
7. Kết quả ngày được cộng thành KPI. `occupancyRate = occupiedRoomNights / availableRoomNights × 100` (0 nếu mẫu số 0); `cancellationRate = cancelledBookings / bookingCount × 100` (0 nếu không có booking). Hủy dựa vào trạng thái hiện tại của booking được tạo trong kỳ. Tiền là dòng tiền theo `PaidAt` UTC, không phải phân bổ doanh thu kế toán theo ngày lưu trú.

### 4.3 Hợp đồng CSV

Header: `Date,Revenue,Bookings,OccupiedRoomNights,AvailableRoomNights`.

- Mỗi dòng là một ngày trong khoảng, ngày `To` không xuất hiện.
- Decimal và số dùng invariant culture; ngày `yyyy-MM-dd`.
- `Revenue` có thể âm nếu refund lớn hơn payment trong ngày.

## 5. Hướng dẫn thao tác

### Khách tìm khách sạn

1. Mở Dashboard, nhập thành phố/địa chỉ/tên khách sạn; chọn ngày đến/đi và số khách/phòng.
2. Bấm tìm kiếm; chờ trạng thái “Đang tìm phòng trống…”. Nếu kết quả rỗng, thử nới ngày/khu vực/số khách/số phòng.
3. Dùng tên loại phòng, giá min/max, tiện ích và sắp xếp; chuyển trang bằng nút phân trang.
4. Bấm khách sạn để xem mô tả, ảnh, giờ/policy, tiện ích và các phòng khả dụng. Giá hiển thị là tham khảo.
5. Đăng nhập tài khoản Customer để lưu tim; mở Yêu thích để xem/gỡ. Không thể dùng wishlist để xác nhận phòng còn trống.

### Admin quản lý ảnh/tiện ích

1. Đăng nhập Admin có `ContentManage`, vào Admin Content.
2. Chọn hotel, scope hotel/room và phòng nếu là scope room.
3. Tạo/sửa hoặc vô hiệu hóa tiện ích; bật/tắt tiện ích trong danh sách gắn với scope hiện tại.
4. Chọn file ảnh hợp lệ trong giới hạn giao diện, nhập alt text; tải lên. Sau đó đặt ảnh chính, sắp thứ tự hoặc xóa. Dùng Làm mới để đọc lại dữ liệu từ API.
5. Các lỗi quyền, scope, file hoặc giới hạn gallery được hiển thị trong trang; không coi thao tác là thành công nếu API trả lỗi.

### Admin xem báo cáo

1. Đăng nhập tài khoản Admin có `ReportsView`; vào Admin Overview.
2. Chọn `Từ ngày`, `Đến trước ngày` và hotel hoặc “Toàn hệ thống”.
3. Chờ KPI, chart và bảng tải xong; nếu API lỗi, dùng Tải lại hoặc sửa filter.
4. Chọn Xuất CSV để tải dữ liệu theo cùng filter. Đối chiếu tổng ngày với KPI và hiểu doanh thu là thu tiền trừ refund theo ngày thanh toán.
5. Nếu cập nhật policy, chọn đúng khách sạn rồi nhập nội dung và lưu. Policy chỉ để hiển thị; quy tắc thanh toán/hoàn do module hiện hữu quyết định.

## 6. API tham khảo

| Chức năng | Endpoint | Quyền |
| --- | --- | --- |
| Tìm kiếm/detail | `GET /api/discovery/hotels`, `GET /api/discovery/hotels/{id}` | Public |
| Rating | `GET /api/hotels/{id}/rating` | Public |
| Danh mục tiện ích | `GET /api/amenities` | Public |
| Quản trị tiện ích/gallery | `POST/PUT/DELETE /api/amenities...`, `/api/hotels/{id}/amenities...`, `/api/hotels/{id}/images...` | `ContentManage` |
| Wishlist cá nhân | `GET/PUT/DELETE /api/me/wishlist...` | `WishlistSelfManage` |
| Báo cáo | `GET /api/admin/reports/overview`, `/export` | `ReportsView` + Admin |
| Policy hiển thị | `PUT /api/hotels/{id}/policy` | `PoliciesManage` + Admin |

## 7. Kiểm thử và giới hạn xác nhận

Theo ghi nhận tại `THUAN_PROGRESS.md` ngày 15/11/2026:

- Backend: 215 pass, 0 fail, 5 SQL opt-in skip (220 tổng); Discovery subset 22 pass, 1 SQL opt-in skip.
- Frontend Node tests: 19 pass; TypeScript và production build pass; browser smoke 24 checks ở desktop 1440/mobile 390.
- Browser smoke dùng fixture API; backend test dùng InMemory/SQLite. Không xác nhận SQL Server thật hoặc database triển khai.
- Không sửa schema, SQL, entity, DbContext, migration; không chạy seed/script SQL. Diff database mapping không đổi.
- Hạn chế sản phẩm còn lại: không có sắp xếp theo rating/popularity; giá Discovery là BasePrice tham khảo; nguồn cung báo cáo dựa trên trạng thái hiện tại, không tái dựng lịch sử; các nghiệp vụ booking/payment gốc tiếp tục do module của nhóm quyết định.

Lệnh kiểm thử đã ghi nhận để chạy lại (chạy từ repo root):

```powershell
dotnet test Backend/HotelBooking.Tests/HotelBooking.Tests.csproj
node --test Frontend/tests/*.test.mjs
```

Để cài/chạy FE theo package-lock: `cd Frontend; npm ci; npm run build`.
