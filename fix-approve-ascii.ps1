$ErrorActionPreference = "Stop"

$enc = New-Object System.Text.UTF8Encoding($false)

# Tim thu muc goc tu DISK (khong go tay ky tu co dau, tranh mojibake + $_ trong bash):
$moveRoot = Get-ChildItem -LiteralPath 'D:\' -Directory -Filter 'MoveVN-2026' | Select-Object -First 1
if ($null -eq $moveRoot) { throw "Chua tim thay MoveVN-2026 o 'D:\'." }

$backendRoot = Get-ChildItem -LiteralPath $moveRoot.FullName -Directory -Filter 'MoveVN-Backend' | Select-Object -First 1
if ($null -eq $backendRoot) { throw "Chua tim thay MoveVN-Backend." }

$filePath = Join-Path $backendRoot.FullName 'src\MoveVN.Application\Modules\Bookings\Services\BookingService.cs'
if (-not (Test-Path -LiteralPath $filePath)) { throw "Khong thay BookingService.cs tai: $filePath" }

$c = [System.IO.File]::ReadAllText($filePath, $enc)

$startMarker = 'public async Task<BookingResponse> ApproveAsync('
$endMarker   = 'public async Task<BookingResponse> RejectAsync('

$startIdx = $c.IndexOf($startMarker, [System.StringComparison]::Ordinal)
if ($startIdx -lt 0) { throw "Khong tim thay ApproveAsync." }
$endIdx = $c.IndexOf($endMarker, $startIdx, [System.StringComparison]::Ordinal)
if ($endIdx -lt 0) { throw "Khong tim thay RejectAsync (sau ApproveAsync)." }

$newMethod = @'
    public async Task<BookingResponse> ApproveAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking khong ton tai.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Ban khong co quyen xu ly booking nay." });

        if (booking.Status != "Pending")
            throw new ValidationException(new[] { "Booking khong o trang thai cho duyet." });

        if (booking.StartDate <= DateTime.UtcNow)
            throw new ValidationException(new[] { "Da den gio nhan xe, booking khong the duoc duyet." });

        // Redis lock theo vehicle: chận race "2 owner duyệt 2 booking trùng lịch cùng lúc" trong
        // 1 critical section — approve này phải commit Approved (re-check overlap TỪ DB LIVE +
        // set status) làm 1 khối atomic. Y hệt pattern create/cancel. Email/notify để NGOÀI lock.
        var lockHandle = await _redisLockService.AcquireLockAsync(
            $"booking:approve:{booking.VehicleId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (lockHandle is null)
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);

        try
        {
            var hasOverlap = await _repo.HasOverlapAsync(
                booking.VehicleId,
                booking.StartDate,
                booking.EndDate,
                booking.Id,
                cancellationToken intercepted);
            if (hasOverlap)
                throw new ValidationException(new[] { "Xe da co nguoi dat trong khoang thoi gian nay, khong the duyet." });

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
                await _emailSender.SendDepositRequestAsync(
                    customer.Email,
                    customer.FullName,
                    booking.BookingCode,
                    $"{vehicle.BrandId} {vehicle.Year}",
                    booking.DepositAmount,
                    cancellationToken);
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

$c = $c.Remove($startIdx, $endIdx - $startIdx).Insert($startIdx, $newMethod)
[System.IO.File]::WriteAllText($filePath, $c, $enc)

Write-Output ("DONE replaced ApproveAsync. File: " + $filePath)
