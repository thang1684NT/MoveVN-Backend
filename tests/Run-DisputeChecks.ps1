param(
    [string]$PostgresBin = 'C:\Program Files\PostgreSQL\17\bin',
    [switch]$EscrowOnly
)
$ErrorActionPreference = 'Stop'
$filter = 'FullyQualifiedName~Dispute|FullyQualifiedName~TrafficFine'
if ($EscrowOnly) {
    $filter = 'FullyQualifiedName~DisputeEscrow_|FullyQualifiedName~EscrowRelease_RechecksOpenDispute'
}
$filter += '|FullyQualifiedName~AutoRelease_CompletedHeldWithoutCheckout|FullyQualifiedName~RequestSettlement_CompletedWithoutCheckout'
$root = Split-Path -Parent $PSScriptRoot
$run = Join-Path $root ('TestResults\dispute-' + [guid]::NewGuid().ToString('N'))
$db = Join-Path $env:TEMP ('movevn-' + (Split-Path -Leaf $run))
$port = Get-Random -Minimum 55000 -Maximum 59500
$started = $false
$oldBooking = $env:BOOKING_TEST_POSTGRES
$oldMoney = $env:MONEY_TEST_POSTGRES
$oldWallet = $env:PLATFORM_WALLET_USER_ID
Push-Location $root
try {
    New-Item -ItemType Directory -Path $run | Out-Null
    Write-Host "Test results directory: $run"
    & "$PostgresBin\initdb.exe" -D $db -U booking_test --auth=trust --encoding=UTF8 --locale=C > "$run\initdb.log"
    if ($LASTEXITCODE) { throw 'Could not initialize the isolated test database.' }
    $pg = Start-Process -FilePath "$PostgresBin\pg_ctl.exe" -WindowStyle Hidden -PassThru -ArgumentList @(
        '-D', ('"' + $db + '"'), '-l', ('"' + $run + '\postgres.log"'), '-o', ('"-h 127.0.0.1 -p ' + $port + '"'), '-w', 'start'
    )
    $pg.WaitForExit()
    if ($pg.ExitCode) { throw "Could not start the isolated test database. See $run\postgres.log" }
    $started = $true
    & "$PostgresBin\createdb.exe" -h 127.0.0.1 -p $port -U booking_test booking_tests
    if ($LASTEXITCODE) { throw 'Could not create booking_tests.' }
    $env:BOOKING_TEST_POSTGRES = "Host=127.0.0.1;Port=$port;Database=booking_tests;Username=booking_test"
    $env:MONEY_TEST_POSTGRES = $env:BOOKING_TEST_POSTGRES
    $env:PLATFORM_WALLET_USER_ID = $null
    & dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --no-restore -m:1 --filter $filter --logger 'trx;LogFileName=disputes.trx' --results-directory $run -- xUnit.ParallelizeTestCollections=false xUnit.MaxParallelThreads=1
    $code = $LASTEXITCODE
} finally {
    $env:BOOKING_TEST_POSTGRES = $oldBooking
    $env:MONEY_TEST_POSTGRES = $oldMoney
    $env:PLATFORM_WALLET_USER_ID = $oldWallet
    Pop-Location
    if ($started) {
        & "$PostgresBin\pg_ctl.exe" -D $db -m fast -w stop
        if ($LASTEXITCODE) { throw "Check test server shutdown at $db" }
    }
}
exit $code
