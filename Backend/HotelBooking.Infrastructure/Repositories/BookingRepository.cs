using HotelBooking.Application.Interfaces;
using HotelBooking.Domain.Entities;
using HotelBooking.Domain.Enums;
using HotelBooking.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

using RoomPersistenceDbContext = HotelBooking.Infrastructure.Persistence.HotelBookingDbContext;

namespace HotelBooking.Infrastructure.Repositories;

public class BookingRepository : IBookingRepository
{
    private readonly HotelBookingDBContext _context;
    private readonly RoomPersistenceDbContext? _roomContext;

    public BookingRepository(
        HotelBookingDBContext context,
        RoomPersistenceDbContext? roomContext = null)
    {
        _context = context;
        _roomContext = roomContext;
    }

    public async Task<Booking?> GetByIdAsync(long bookingId)
    {
        return await _context.Bookings.Include(b => b.BookingDetails).FirstOrDefaultAsync(b => b.BookingId == bookingId);
    }

    public async Task<Booking?> GetByIdWithDetailsAsync(long bookingId)
    {
        return await _context.Bookings
            .AsNoTracking()
            .Include(b => b.BookingDetails)
            .Include(b => b.BookingGuests)
            .Include(b => b.Voucher)
            .Include(b => b.StatusHistories.OrderByDescending(h => h.ChangedAt))
            .FirstOrDefaultAsync(b => b.BookingId == bookingId);
    }

    public async Task<Booking?> GetByCodeAsync(string bookingCode)
    {
        return await _context.Bookings
            .AsNoTracking()
            .Include(b => b.BookingDetails)
            .Include(b => b.BookingGuests)
            .Include(b => b.Voucher)
            .Include(b => b.StatusHistories.OrderByDescending(h => h.ChangedAt))
            .FirstOrDefaultAsync(b => b.BookingCode == bookingCode);
    }

    public async Task<List<Booking>> GetListAsync(
        long? customerId,
        string? status,
        string? paymentStatus,
        DateOnly? fromDate,
        DateOnly? toDate,
        int pageIndex,
        int pageSize,
        long? staffUserId = null)
    {
        var query = _context.Bookings
            .Include(b => b.BookingDetails)
            .AsNoTracking()
            .AsQueryable();

        if (customerId.HasValue)
        {
            query = query.Where(b => b.CustomerId == customerId.Value);
        }

        // Lọc theo phân khu của Nhân viên (nếu có staffUserId)
        if (staffUserId.HasValue && _roomContext != null)
        {
            var assignedAreaIds = await GetAssignedAreaIdsAsync(staffUserId.Value);

            if (assignedAreaIds.Count == 0)
            {
                return new List<Booking>();
            }

            var assignedRoomIds = await _roomContext.Rooms
                .Where(r => assignedAreaIds.Contains(r.AreaId))
                .Select(r => r.RoomId)
                .ToListAsync();

            if (assignedRoomIds.Count == 0)
            {
                return new List<Booking>();
            }

            query = query.Where(b => b.BookingDetails.Any(bd => assignedRoomIds.Contains(bd.RoomId)));
        }

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<BookingStatus>(status, true, out var parsedStatus))
        {
            query = query.Where(b => b.BookingStatus == parsedStatus);
        }

        if (!string.IsNullOrWhiteSpace(paymentStatus))
        {
            query = query.Where(b => b.PaymentStatus == paymentStatus);
        }

        if (fromDate.HasValue)
        {
            query = query.Where(b => b.CheckInDate >= fromDate.Value);
        }

        if (toDate.HasValue)
        {
            query = query.Where(b => b.CheckOutDate <= toDate.Value);
        }

        return await query
            .OrderByDescending(b => b.CreatedAt)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();
    }

    public async Task<int> GetCountAsync(
        long? customerId,
        string? status,
        string? paymentStatus,
        DateOnly? fromDate,
        DateOnly? toDate,
        long? staffUserId = null)
    {
        var query = _context.Bookings.AsQueryable();

        if (customerId.HasValue)
        {
            query = query.Where(b => b.CustomerId == customerId.Value);
        }

        if (staffUserId.HasValue && _roomContext != null)
        {
            var assignedAreaIds = await GetAssignedAreaIdsAsync(staffUserId.Value);

            if (assignedAreaIds.Count == 0) return 0;

            var assignedRoomIds = await _roomContext.Rooms
                .Where(r => assignedAreaIds.Contains(r.AreaId))
                .Select(r => r.RoomId)
                .ToListAsync();

            if (assignedRoomIds.Count == 0) return 0;

            query = query.Where(b => b.BookingDetails.Any(bd => assignedRoomIds.Contains(bd.RoomId)));
        }

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<BookingStatus>(status, true, out var parsedStatus))
        {
            query = query.Where(b => b.BookingStatus == parsedStatus);
        }

        if (!string.IsNullOrWhiteSpace(paymentStatus))
        {
            query = query.Where(b => b.PaymentStatus == paymentStatus);
        }

        if (fromDate.HasValue)
        {
            query = query.Where(b => b.CheckInDate >= fromDate.Value);
        }

        if (toDate.HasValue)
        {
            query = query.Where(b => b.CheckOutDate <= toDate.Value);
        }

        return await query.CountAsync();
    }

    public async Task<bool> IsStaffAssignedToBookingAsync(long bookingId, long staffUserId)
    {
        if (_roomContext == null) return true;

        var bookingRoomIds = await _context.BookingDetails
            .Where(bd => bd.BookingId == bookingId)
            .Select(bd => bd.RoomId)
            .ToListAsync();

        if (bookingRoomIds.Count == 0) return false;

        // Cùng phạm vi với Staff Portal: phân khu được giao + các phân khu con (Zone → Building).
        var areaIds = await GetAssignedAreaIdsAsync(staffUserId);
        if (areaIds.Count == 0) return false;

        return await _roomContext.Rooms
            .AnyAsync(r => bookingRoomIds.Contains(r.RoomId) && areaIds.Contains(r.AreaId));
    }

    public async Task<Dictionary<long, BookingRoomDisplay>> GetRoomDisplayInfoAsync(IReadOnlyCollection<long> roomIds)
    {
        if (_roomContext == null || roomIds.Count == 0) return new Dictionary<long, BookingRoomDisplay>();
        var rooms = await _roomContext.Rooms.AsNoTracking()
            .Where(r => roomIds.Contains(r.RoomId))
            .Select(r => new { r.RoomId, r.RoomTypeId, r.RoomType.HotelId, r.RoomType.RoomTypeName, r.RoomNumber })
            .ToListAsync();
        var hotelIds = rooms.Select(r => r.HotelId).Distinct().ToList();
        // Entity khách sạn trong context này không ánh xạ cột tên → đọc trực tiếp bằng Dapper.
        var hotelNames = hotelIds.Count == 0 || !_roomContext.Database.IsRelational() ? new Dictionary<int, string>() : (await Dapper.SqlMapper.QueryAsync<(int HotelId, string HotelName)>(
                _roomContext.Database.GetDbConnection(),
                "SELECT HotelId, HotelName FROM Hotels WHERE HotelId IN @Ids", new { Ids = hotelIds }))
            .ToDictionary(h => h.HotelId, h => h.HotelName);
        // Ảnh theo HẠNG phòng (khách đặt theo hạng): ảnh tải lên của chính phòng → ảnh tải lên của phòng cùng hạng
        // → ảnh mẫu của phòng → ảnh chính của khách sạn. Giống quy tắc ở trang chi tiết khách sạn.
        static bool Uploaded(string? url) => url != null && url.StartsWith("/api/", StringComparison.Ordinal);
        var typeIds = rooms.Select(r => r.RoomTypeId).Distinct().ToList();
        var typeImages = await (from i in _roomContext.RoomImages.AsNoTracking()
                                join r in _roomContext.Rooms.AsNoTracking() on i.RoomId equals r.RoomId
                                where typeIds.Contains(r.RoomTypeId)
                                select new { i.RoomId, r.RoomTypeId, i.ImageUrl, i.IsPrimary, i.DisplayOrder })
            .ToListAsync();
        string? Best(IEnumerable<string?> urls) => urls.FirstOrDefault(Uploaded) ?? urls.FirstOrDefault(u => u != null);
        var roomImages = typeImages.GroupBy(i => i.RoomId).ToDictionary(g => g.Key,
            g => g.OrderByDescending(i => i.IsPrimary).ThenBy(i => i.DisplayOrder).Select(i => i.ImageUrl).ToList());
        var typeUploaded = typeImages.Where(i => Uploaded(i.ImageUrl)).GroupBy(i => i.RoomTypeId).ToDictionary(g => g.Key,
            g => g.OrderByDescending(i => i.IsPrimary).ThenBy(i => i.RoomId).ThenBy(i => i.DisplayOrder).First().ImageUrl);
        string? RoomImage(long roomId, int typeId)
        {
            var own = roomImages.GetValueOrDefault(roomId);
            var ownUploaded = own?.FirstOrDefault(Uploaded);
            return ownUploaded ?? typeUploaded.GetValueOrDefault(typeId) ?? (own == null ? null : Best(own));
        }
        var hotelImages = (await _roomContext.HotelImages.AsNoTracking()
                .Where(i => hotelIds.Contains(i.HotelId))
                .Select(i => new { i.HotelId, i.ImageUrl, i.IsPrimary, i.DisplayOrder })
                .ToListAsync())
            .GroupBy(i => i.HotelId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(i => i.IsPrimary).ThenBy(i => i.DisplayOrder).First().ImageUrl);
        return rooms.ToDictionary(
            r => r.RoomId,
            r => new BookingRoomDisplay(
                hotelNames.GetValueOrDefault(r.HotelId, string.Empty),
                r.RoomTypeName,
                RoomImage(r.RoomId, r.RoomTypeId) ?? hotelImages.GetValueOrDefault(r.HotelId),
                r.RoomNumber));
    }

    public async Task<List<int>> GetAssignedAreaIdsAsync(long staffUserId)
    {
        if (_roomContext == null) return new List<int>();

        var assigned = await _roomContext.StaffAreaAssignments
            .Where(saa => saa.UserId == staffUserId && saa.IsActive)
            .Select(saa => saa.AreaId)
            .ToListAsync();
        if (assigned.Count == 0) return assigned;

        // Gồm cả phân khu con (VD: được giao "Khu A" thì quản lý luôn "Tòa A1").
        return await _roomContext.HotelAreas
            .Where(a => assigned.Contains(a.AreaId) || (a.ParentAreaId.HasValue && assigned.Contains(a.ParentAreaId.Value)))
            .Select(a => a.AreaId)
            .ToListAsync();
    }

    public async Task<bool> IsRoomBookedAsync(long roomId, DateOnly checkIn, DateOnly checkOut, long? excludeBookingId = null)
    {
        var query = _context.BookingDetails
            .Where(d => d.RoomId == roomId)
            .Where(d => d.Booking.BookingStatus == BookingStatus.Confirmed || d.Booking.BookingStatus == BookingStatus.CheckedIn ||
                (d.Booking.BookingStatus == BookingStatus.Pending && (d.Booking.HoldExpiresAt == null || d.Booking.HoldExpiresAt > DateTime.UtcNow)))
            .Where(d => d.Booking.CheckInDate < checkOut && d.Booking.CheckOutDate > checkIn);

        if (excludeBookingId.HasValue)
        {
            query = query.Where(d => d.BookingId != excludeBookingId.Value);
        }

        return await query.AnyAsync();
    }

    public async Task AddAsync(Booking booking)
    {
        await _context.Bookings.AddAsync(booking);
    }

    public Task<bool> TryReserveAsync(Booking booking) => new RoomInventoryRepository(_context).Reserve(booking);
    public Task<ReservationOutcome> TryReserveAsync(Booking booking, Func<Task<bool>> withinTransaction)
        => new RoomInventoryRepository(_context).ReserveWith(booking, withinTransaction);
    public Task<bool> AreRoomsAvailableForRescheduleAsync(long bookingId, IReadOnlyCollection<long> roomIds, DateOnly checkIn, DateOnly checkOut)
        => new RoomInventoryRepository(_context).AreFree(roomIds, checkIn, checkOut, bookingId);
    public Task<bool> TrySaveReservedAsync(Booking booking) => new RoomInventoryRepository(_context).Reserve(booking, updating: true);
    public async Task<HotelBooking.Application.Common.CustomerBookingStats> GetCustomerBookingStatsAsync(long customerId)
    {
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var mine = _context.Bookings.AsNoTracking().Where(b => b.CustomerId == customerId);
        var holds = await mine.CountAsync(b => b.BookingStatus == BookingStatus.Pending && b.HoldExpiresAt != null && b.HoldExpiresAt > now);
        var payAtHotel = await mine.CountAsync(b => b.PaymentMethod == "Cash" && b.PaymentStatus == "Unpaid"
            && (b.BookingStatus == BookingStatus.Pending || b.BookingStatus == BookingStatus.Confirmed) && b.CheckOutDate > today);
        var noShows = await mine.CountAsync(b => b.BookingStatus == BookingStatus.Cancelled && b.CancellationReason != null && b.CancellationReason.StartsWith("No-Show"));
        return new(holds, payAtHotel, noShows);
    }
    public Task<long?> FindAlternativeRoomAsync(long roomId, DateOnly checkIn, DateOnly checkOut, IReadOnlyCollection<long> exclude)
        => new RoomInventoryRepository(_context).FindAlternative(roomId, checkIn, checkOut, exclude);
    public Task<List<RoomChangeOption>> RoomChangeOptionsAsync(long bookingId, long currentRoomId, DateOnly checkIn, DateOnly checkOut, IReadOnlyCollection<int>? areaIds)
        => new RoomInventoryRepository(_context).RoomChangeOptions(bookingId, currentRoomId, checkIn, checkOut, areaIds);

    public Task UpdateAsync(Booking booking)
    {
        _context.Bookings.Update(booking);
        return Task.CompletedTask;
    }

    public async Task AddStatusHistoryAsync(BookingStatusHistory history)
    {
        await _context.BookingStatusHistory.AddAsync(history);
    }

    public async Task SaveChangesAsync()
    {
        await _context.SaveChangesAsync();
    }
}
