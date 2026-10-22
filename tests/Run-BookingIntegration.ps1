param(
    [string]$PostgresBin = 'C:\Program Files\PostgreSQL\17\bin',
    [int]$Port = 55440
)
$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot
$testRoot = Join-Path $backendRoot ('tmp\booking-verification-' + [guid]::NewGuid().ToString('N'))
$testCluster = Join-Path $testRoot 'postgres'
New-Item -ItemType Directory -Path $testRoot | Out-Null
$oldMoney = $env:MONEY_TEST_POSTGRES
$oldBooking = $env:BOOKING_TEST_POSTGRES
$started = $false
Push-Location $backendRoot
try {
    & (Join-Path $PostgresBin 'initdb.exe') -D $testCluster -U booking_test --auth=trust --encoding=UTF8 --locale=C > (Join-Path $testRoot 'initdb.log')
    if ($LASTEXITCODE -ne 0) { throw 'Could not initialize isolated test PostgreSQL.' }
    & (Join-Path $PostgresBin 'pg_ctl.exe') -D $testCluster -l (Join-Path $testRoot 'postgres.log') -o "-h 127.0.0.1 -p $Port" -w start
    if ($LASTEXITCODE -ne 0) { throw 'Could not start isolated test PostgreSQL. Check the port and postgres.log.' }
    $started = $true
    & (Join-Path $PostgresBin 'createdb.exe') -h 127.0.0.1 -p $Port -U booking_test booking_tests
    if ($LASTEXITCODE -ne 0) { throw 'Could not create isolated booking_tests database.' }
    $env:MONEY_TEST_POSTGRES = "Host=127.0.0.1;Port=$Port;Database=booking_tests;Username=booking_test"
    $env:BOOKING_TEST_POSTGRES = $env:MONEY_TEST_POSTGRES
    # Redis test uses only expiring random keys if explicit BOOKING_TEST_REDIS_URL/TOKEN are supplied.
    & dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --filter 'FullyQualifiedName~Booking|FullyQualifiedName~PaymentService|FullyQualifiedName~Dispute|FullyQualifiedName~TrafficFine|FullyQualifiedName~Checkout|FullyQualifiedName~SupportTicket|FullyQualifiedName~MoneyPostgresTests|FullyQualifiedName~AuditOutboxPostgresTests|FullyQualifiedName~VehicleAvailability|FullyQualifiedName~Turnaround' --logger 'trx;LogFileName=booking-integration.trx' --results-directory $testRoot --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw "Booking integration tests failed; results: $testRoot" }
    Write-Host "Verification passed. Results: $testRoot"
}
finally {
    $env:MONEY_TEST_POSTGRES = $oldMoney
    $env:BOOKING_TEST_POSTGRES = $oldBooking
    if ($started) { & (Join-Path $PostgresBin 'pg_ctl.exe') -D $testCluster -m fast -w stop }
    Pop-Location
}
