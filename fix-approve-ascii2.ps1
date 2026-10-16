$ErrorActionPreference = "Stop"

$enc = New-Object System.Text.UTF8Encoding($false)

# Full wildcard path thang toi file - tranh mojibake khi go tay ky tu co dau.
# '?????' = "Do An" (5 ky tu), 'MoveVN-????' = "MoveVN-2026".
$wildcardPath = 'D:\?????\MoveVN-????\MoveVN-Backend\src\MoveVN.Application\Modules\Bookings\Services\BookingService.cs'

$file = Get-Item -Path $wildcardPath -ErrorAction Stop | Select-Object -First 1
if ($null -eq $file) { throw "Khong tim thay BookingService.cs." }
$p = $file.FullName

$c = [System.IO.File]::ReadAllText($p, $enc)

$startMarker = 'public async Task<BookingResponse> ApproveAsync('
$endMarker   = 'public async Task<BookingResponse> RejectAsync('

$startIdx = $c.IndexOf($startMarker, [System.StringComparison]::Ordinal)
if ($startIdx -lt 0) { throw "Khong tim thay ApproveAsync." }

$endIdx = $c.IndexOf($endMarker, $startIdx, [System.StringComparison]::Ordinal)
if ($endIdx -lt 0) { throw "Khong tim thay RejectAsync." }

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

        // Redis lock theo vehicle: chong race "2 owner duyet 2 booking trung lich cung luc".
        // Approve phai de Approved LEN booking kia du 2 buoc (re-check overlap + set status)
        // trong 1 critical section. Y het pattern create/cancel. Email + notify de NGOAI lock.
        var lockHandle = await _redisLockService.AcquireLockAsync(
            $"booking:approve:{booking.VehicleId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (lockHandle is null)
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);

        try
        {
            var hasOverlap = await _bookingRepo.HasOverlapAsync(
                booking.VehicleId,
                booking.StartDate,
                booking.EndDate,
                booking.Id,
                cancellationToken);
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
            var vehicle = await _vehicleRepo.GetByIdAsync(booking.VehicleId, cancellationToken);
            if (customer is not null && vehicle is not null)
            {
                var vehicleName = $"{vehicle.BrandId} {vehicle.Year}";
                await _emailSender.SendDepositRequestAsync(
                    customer.Email,
                    customer.FullName,
                    booking.BookingCode,
                    vehicleName,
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

$newC = $c.Remove($startIdx, $endIdx - $startIdx).Insert($startIdx, $newMethod)
[System.IO.File]::WriteAllText($p, $newC, $enc)
Write-Output "DONE. File: $p"
