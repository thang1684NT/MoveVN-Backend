$ErrorActionPreference = "Stop"
$p = "D:\Đồ Án\MoveVN-2026\MoveVN-Backend\src\MoveVN.Application\Modules\Bookings\Services\BookingService.cs"

$enc = New-Object System.Text.UTF8Encoding($false)
$c = [System.IO.File]::ReadAllText($p, $enc)

$startMarker = "public async Task<BookingResponse> ApproveAsync("
$endMarker  = "public async Task<BookingResponse> RejectAsync("

$startIdx = $c.IndexOf($startMarker, [System.StringComparison]::Ordinal)
if ($startIdx -lt 0) { throw "khong tim thay ApproveAsync" }
$rejIdx = $c.IndexOf($endMarker, $startIdx, [System.StringComparison]::Ordinal)
if ($rejIdx -lt 0) { throw "khong tim thay RejectAsync" }

$newMethod = @'
    public async Task<BookingResponse> ApproveAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Bạn không có quyền xử lý booking này." });

        if (booking.Status != "Pending")
            throw new ValidationException(new[] { "Booking không ở trạng thái chờ duyệt." });

        if (booking.StartDate <= DateTime.UtcNow)
            throw new ValidationException(new[] { "Đã đến giờ nhận xe, booking không thể được duyệt." });

        // Redis lock theo vehicle: 2 request duyệt 2 booking trùng lịch cùng lúc phải được
        // serialize — request 2 vào sau sẽ đọc HasOverlap TỪ DB LIVE (sau khi request 1 đã
        // commit "Approved") nên trả true → chặn double-approve. Y hệt pattern create/cancel.
        var lockHandle = await _redisLockService.AcquireLockAsync(
            $"booking:approve:{booking.VehicleId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (lockHandle is null)
            throw new ValidationException(new[] { "Hệ thống đang bận, vui lòng thử lại." });

        try
        {
            var hasOverlap = await _repo.HasOverlapAsync(booking.VehicleId, booking.StartDate, booking.EndDate, booking.Id, cancellationToken);
            if (hasOverlap)
                throw new ValidationException(new[] { "Xe đã có người đặt trong khoảng thời gian này, không thể duyệt." });

            var oldStatus = booking.Status;
            booking.Status = "Approved";
            booking.PaymentDueAt = new[] { DateTime.UtcNow.Add(DepositPaymentWindow), booking.StartDate }.Min();
            booking.UpdatedAt = DateTime.UtcNow;
            _repo.Update(booking);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = oldStatus,
                ToStatus = "Approved",
                ChangedBy = ownerId,
            }, cancellationToken);

            await _repo.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            await _redisLockService.ReleaseLockAsync(lockHandle, cancellationToken);
        }

        try
        {
            var customer = await _userRepo.GetByIdAsync(booking.CustomerId, cancellationToken);
            var vehicle = await _repo.GetVehicleByIdAsync(booking.VehicleId, cancellationToken);
            if (customer is not null && vehicle is not null)
            {
                var vehicleName = $"{vehicle.BrandId} {vehicle.Year}";
                await _emailSender.SendDepositRequestAsync(
                    customer.Email,
                    customer.FullName,
                    booking.BookingCode,
                    vehicleName,
                    booking.DepositAmount,
                    cancellationToken
                );
            }
        }
        catch
        {
            // Email failure should not block the approval
        }

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Booking da duoc duyet",
            booking.DepositAmount > 0
                ? $"{booking.BookingCode} da duoc chu xe duyet. Vui long xac nhan tien coc."
                : $"{booking.BookingCode} da duoc chu xe duyet.",
            "customer",
            $"/customer/bookings/{booking.Id}",
            "BookingApproved",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

'@

$c2 = $c.Remove($startIdx, ($rejIdx - $startIdx)).Insert($startIdx, $newMethod)
[System.IO.File]::WriteAllText($p, $c2, $enc)

Write-Output "DONE startIdx=$startIdx rejIdx=$rejIdx lenOld=$($rejIdx-$startIdx) lenNew=$($newMethod.Length)"
