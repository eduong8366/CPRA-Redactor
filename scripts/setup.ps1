<#
.SYNOPSIS
    Sets up the CPRA Redaction Assistant on this computer and starts it at http://localhost:5288.

.DESCRIPTION
    Checks the prerequisites, chooses passwords for the two demo accounts, builds the web app and the API,
    creates the database, uploads a few synthetic documents and leaves the application running until Ctrl+C.
    Run it again to start the application later: finished steps are skipped and existing data is kept.
    It installs no programs and needs no administrator rights.

.PARAMETER Ai
    Auto    Ollama when it is running with the model, otherwise the pattern rules only (the default).
    Ollama  Like Auto, but stops when Ollama or the model is missing.
    Rules   Pattern rules only.
    Fake    Prepared answers for the sample documents, without a model. Shows the screens, proves nothing.

.PARAMETER Model
    The Ollama model. The default is the one the project was evaluated with.

.PARAMETER PullModel
    Downloads the model (about 5 GB) when Ollama is running without it.

.PARAMETER NoSamples
    Leaves out the sample requests and documents.

.PARAMETER NoBrowser
    Does not open the browser.

.PARAMETER SetupOnly
    Stops the application after the setup instead of leaving it running.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\setup.ps1

.NOTES
    To use another SQL Server than LocalDB, set $env:ConnectionStrings__Redactor to its connection string first.
#>
[CmdletBinding()]
param(
    [ValidateSet('Auto', 'Ollama', 'Rules', 'Fake')]
    [string] $Ai = 'Auto',
    [string] $Model = 'qwen3:8b',
    [switch] $PullModel,
    [switch] $NoSamples,
    [switch] $NoBrowser,
    [switch] $SetupOnly
)

# Works in Windows PowerShell 5.1 and PowerShell 7. Keep this file ASCII: 5.1 reads it in the ANSI code page.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Net.Http

$root = Split-Path -Parent $PSScriptRoot
$apiDir = Join-Path $root 'src\Redactor.Api'
$webDir = Join-Path $root 'src\Redactor.Web'
$appUrl = 'http://localhost:5288'
$ollamaUrl = if ($env:Llm__Ollama__BaseUrl) { $env:Llm__Ollama__BaseUrl.TrimEnd('/') } else { 'http://localhost:11434' }

# Two requests with documents from the synthetic dev set. A request is recognized by its description.
$samples = @(
    @{ Description = 'Sample: incident report and code-enforcement case file for one neighborhood.'; Files = @('dev-001.pdf', 'dev-010.pdf') },
    @{ Description = 'Sample: staff emails and an accommodation letter about a public meeting.'; Files = @('dev-003.pdf', 'dev-008.pdf') }
)

function Write-Step([string] $Text) { Write-Host "`n== $Text" -ForegroundColor Cyan }
function Write-Ok([string] $Text) { Write-Host "   OK: $Text" }
function Write-Note([string] $Text) { Write-Host "   NOTE: $Text" -ForegroundColor Yellow }

# A problem the person can fix: shown as text, without a stack trace.
function Stop-Setup([string] $Text) { throw [System.OperationCanceledException]::new($Text) }

function Test-Program([string] $Name) { $null -ne (Get-Command $Name -CommandType Application -ErrorAction SilentlyContinue) }

function Invoke-Program([string] $What, [string] $Program, [string[]] $Arguments) {
    & $Program @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { Stop-Setup "$What failed (exit code $LASTEXITCODE). The output above says why." }
}

function Test-Prerequisites {
    if ($env:OS -ne 'Windows_NT') {
        Stop-Setup 'This script is for Windows. On other systems, follow the manual steps in README.md.'
    }

    if (-not (Test-Program 'dotnet') -or -not (@(& dotnet --list-sdks) -match '^10\.')) {
        Stop-Setup 'The .NET 10 SDK is missing. Install it with "winget install Microsoft.DotNet.SDK.10", open a new terminal and run this again.'
    }
    Write-Ok '.NET 10 SDK'

    if (-not (Test-Program 'node')) {
        Stop-Setup 'Node.js is missing. Install it with "winget install OpenJS.NodeJS.LTS", open a new terminal and run this again.'
    }
    $node = [version]((& node --version).TrimStart('v'))
    $supported = ($node.Major -eq 22 -and $node -ge [version]'22.22.3') -or ($node.Major -eq 24 -and $node -ge [version]'24.15.0') -or $node.Major -ge 26
    if (-not $supported) {
        Stop-Setup "Node.js $node is not supported by Angular 22. Install 24.15 or later (24.x), or 26 or later, with `"winget install OpenJS.NodeJS.LTS`"."
    }
    Write-Ok "Node.js $node"

    if ($env:ConnectionStrings__Redactor) {
        Write-Ok 'SQL Server from $env:ConnectionStrings__Redactor'
    }
    else {
        if (-not (Test-Program 'sqllocaldb')) {
            Stop-Setup ('SQL Server LocalDB is missing. Install it from https://learn.microsoft.com/sql/database-engine/configure-windows/sql-server-express-localdb ' +
                'and open a new terminal, or set $env:ConnectionStrings__Redactor to the connection string of another SQL Server.')
        }
        if (@(& sqllocaldb info) -notcontains 'MSSQLLocalDB') {
            Invoke-Program 'Creating the LocalDB instance' 'sqllocaldb' @('create', 'MSSQLLocalDB')
        }
        Invoke-Program 'Starting LocalDB' 'sqllocaldb' @('start', 'MSSQLLocalDB')
        Write-Ok 'SQL Server LocalDB'
    }

    $port = ([uri]$appUrl).Port
    $listeners = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
    if (@($listeners | Where-Object { $_.Port -eq $port }).Count -gt 0) {
        Stop-Setup "Port $port is in use. If the application is already running, open $appUrl. Otherwise stop the program that uses the port."
    }
}

# Returns @{ Provider; Label } for the application. Never starts or installs Ollama.
function Select-AiProvider {
    if ($Ai -eq 'Rules') { Write-Ok 'pattern rules only'; return @{ Provider = 'None'; Label = 'off (pattern rules only)' } }
    if ($Ai -eq 'Fake') {
        Write-Note 'Prepared answers, not a model: they fit the sample documents only.'
        return @{ Provider = 'Fake'; Label = 'prepared answers for the sample documents (no model)' }
    }

    $problem = $null
    try {
        $installed = @((Invoke-RestMethod -Uri "$ollamaUrl/api/tags" -TimeoutSec 5).models | ForEach-Object { $_.name })
        $wanted = if ($Model.Contains(':')) { $Model } else { "${Model}:latest" }
        if ($installed -notcontains $wanted) {
            if ($PullModel) {
                Write-Host "   Downloading $Model. This can take a while."
                Invoke-RestMethod -Uri "$ollamaUrl/api/pull" -Method Post -ContentType 'application/json' -TimeoutSec 7200 `
                    -Body (@{ model = $Model; stream = $false } | ConvertTo-Json) | Out-Null
            }
            else {
                $problem = "Ollama is running but does not have the model. Run `"ollama pull $Model`" (about 5 GB for the default model), or use -PullModel."
            }
        }
    }
    catch {
        $problem = "Ollama does not answer at $ollamaUrl. Install it with `"winget install Ollama.Ollama`" or start it, then run `"ollama pull $Model`"."
        if ($PullModel -and $_.Exception.Message) { $problem += " ($($_.Exception.Message))" }
    }

    if (-not $problem) {
        # The first load can take minutes. An empty request loads the model, with the context size the application uses.
        Write-Host "   Loading $Model. The first time can take a few minutes."
        try {
            $body = @{ model = $Model; keep_alive = '30m'; options = @{ num_ctx = 8192 } } | ConvertTo-Json
            Invoke-RestMethod -Uri "$ollamaUrl/api/generate" -Method Post -ContentType 'application/json' -TimeoutSec 600 -Body $body | Out-Null
            Write-Ok "Ollama with $Model"
            return @{ Provider = 'Ollama'; Label = "local model $Model (Ollama)" }
        }
        catch { $problem = "Ollama could not load ${Model}: $($_.Exception.Message)" }
    }

    if ($Ai -eq 'Ollama') { Stop-Setup $problem }
    Write-Note $problem
    Write-Note 'Continuing with the pattern rules only: names, home addresses and medical details will not be suggested.'
    return @{ Provider = 'None'; Label = 'off (pattern rules only)' }
}

function New-Password {
    # 24 random characters, with the kinds Identity asks for added at the end.
    $bytes = New-Object byte[] 18
    $generator = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $generator.GetBytes($bytes) } finally { $generator.Dispose() }
    return ([Convert]::ToBase64String($bytes) -replace '\+', 'p' -replace '/', 's') + '-Aa1'
}

# Passwords live in .NET user-secrets, outside the repository. Existing ones are kept.
function Get-DemoPassword([string] $Name) {
    $fromEnvironment = [Environment]::GetEnvironmentVariable("DemoUsers__$Name")
    if ($fromEnvironment) { return $fromEnvironment }

    $line = @(& dotnet user-secrets list --project $apiDir) | Where-Object { $_ -like "DemoUsers:$Name = *" } | Select-Object -First 1
    if ($line) { return $line.Substring("DemoUsers:$Name = ".Length) }

    $password = New-Password
    & dotnet user-secrets set "DemoUsers:$Name" $password --project $apiDir | Out-Null
    if ($LASTEXITCODE -ne 0) { Stop-Setup 'The demo password could not be saved with dotnet user-secrets.' }
    return $password
}

function Build-Application {
    Push-Location $webDir
    try {
        # npm writes this file at the end of an install, so an older one means the packages changed since.
        $marker = Join-Path $webDir 'node_modules\.package-lock.json'
        $lock = Join-Path $webDir 'package-lock.json'
        if (-not (Test-Path $marker) -or (Get-Item $marker).LastWriteTimeUtc -lt (Get-Item $lock).LastWriteTimeUtc) {
            Invoke-Program 'Installing the web packages' 'npm.cmd' @('ci', '--no-fund', '--no-audit')
        }
        Invoke-Program 'Building the web app' 'npm.cmd' @('run', 'build')
    }
    finally { Pop-Location }
    Invoke-Program 'Building the API' 'dotnet' @('build', $apiDir, '--nologo', '--verbosity', 'quiet')
}

function Start-Application([hashtable] $Provider, [string] $StaffPassword, [string] $SupervisorPassword) {
    # The built program is started directly (not with "dotnet run") so there is one process to stop.
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    $start.Arguments = '"' + (Join-Path $apiDir 'bin\Debug\net10.0\Redactor.Api.dll') + '"'
    $start.WorkingDirectory = $apiDir
    $start.UseShellExecute = $false
    $settings = @{
        ASPNETCORE_ENVIRONMENT        = 'Development'
        ASPNETCORE_URLS               = $appUrl
        DemoUsers__StaffPassword      = $StaffPassword
        DemoUsers__SupervisorPassword = $SupervisorPassword
        Llm__Provider                 = $Provider.Provider
        Llm__Model                    = if ($Provider.Provider -eq 'Ollama') { $Model } else { '' }
        Logging__LogLevel__Default    = 'Warning'
    }
    foreach ($name in $settings.Keys) { $start.EnvironmentVariables[$name] = $settings[$name] }
    $process = [System.Diagnostics.Process]::Start($start)

    $deadline = (Get-Date).AddMinutes(3)
    while ($true) {
        if ($process.HasExited) { Stop-Setup 'The application stopped while starting. The output above says why.' }
        try {
            Invoke-WebRequest -Uri "$appUrl/health/ready" -UseBasicParsing -TimeoutSec 5 | Out-Null
            return $process
        }
        catch {
            if ((Get-Date) -gt $deadline) {
                $process.Kill()
                Stop-Setup 'The application did not become ready within three minutes.'
            }
            Start-Sleep -Milliseconds 500
        }
    }
}

# One browser-like session: cookies plus the antiforgery header the API asks for.
function New-Session {
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.CookieContainer = New-Object System.Net.CookieContainer
    $client = New-Object System.Net.Http.HttpClient $handler
    $client.BaseAddress = [uri]$appUrl
    return @{ Client = $client; Cookies = $handler.CookieContainer }
}

function Invoke-Api([hashtable] $Session, [string] $Method, [string] $Path, $Body = $null) {
    $request = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::new($Method)), $Path
    $token = $Session.Cookies.GetCookies([uri]$appUrl)['XSRF-TOKEN']
    if ($token) { $request.Headers.Add('X-XSRF-TOKEN', [uri]::UnescapeDataString($token.Value)) }
    if ($Body -is [System.Net.Http.HttpContent]) { $request.Content = $Body }
    elseif ($null -ne $Body) {
        $request.Content = New-Object System.Net.Http.StringContent ($Body | ConvertTo-Json), ([Text.Encoding]::UTF8), 'application/json'
    }

    $response = $Session.Client.SendAsync($request).GetAwaiter().GetResult()
    $text = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    if (-not $response.IsSuccessStatusCode) {
        throw [System.InvalidOperationException]::new("$Method $Path answered $([int]$response.StatusCode). $text")
    }
    if ($text) { return $text | ConvertFrom-Json }
}

function Connect-Staff([string] $Password) {
    $session = New-Session
    Invoke-Api $session 'GET' '/api/v1/auth/antiforgery' | Out-Null
    try { Invoke-Api $session 'POST' '/api/v1/auth/login' @{ email = 'staff@demo.test'; password = $Password } | Out-Null }
    catch [System.InvalidOperationException] {
        if ($_.Exception.Message -notmatch 'answered 401') { throw }
        Stop-Setup ('staff@demo.test could not sign in: this database holds the account with an older password. Set the old one with ' +
            '"dotnet user-secrets set DemoUsers:StaffPassword <password> --project src/Redactor.Api" (and SupervisorPassword), or use a new ' +
            'database by setting $env:ConnectionStrings__Redactor.')
    }
    # Signing in changes the user the token belongs to.
    Invoke-Api $session 'GET' '/api/v1/auth/antiforgery' | Out-Null
    return $session
}

function Get-RequestByDescription([hashtable] $Session, [string] $Description) {
    $page = 1
    do {
        $list = Invoke-Api $Session 'GET' "/api/v1/requests?page=$page&pageSize=100"
        $found = $list.items | Where-Object { $_.description -eq $Description } | Select-Object -First 1
        if ($found) { return $found }
        $page++
    } while (@($list.items).Count -gt 0 -and ($page - 1) * $list.pageSize -lt $list.total)
}

function Add-Samples([hashtable] $Session) {
    $uploaded = @()
    foreach ($sample in $samples) {
        $request = Get-RequestByDescription $Session $sample.Description
        if (-not $request) {
            # Two days ago is in the past in every time zone the agency could be in.
            $received = (Get-Date).AddDays(-2).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
            $request = Invoke-Api $Session 'POST' '/api/v1/requests' @{ description = $sample.Description; receivedDate = $received }
        }

        # Documents are deleted after 7 days, so a later run uploads them again.
        $present = @(Invoke-Api $Session 'GET' "/api/v1/requests/$($request.id)/documents" | ForEach-Object { $_ } | ForEach-Object { $_.fileName })
        foreach ($file in $sample.Files | Where-Object { $present -notcontains $_ }) {
            $path = Join-Path $root "data\synthetic\dev\$file"
            $content = New-Object System.Net.Http.ByteArrayContent (, [IO.File]::ReadAllBytes($path))
            $content.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::Parse('application/pdf')
            $form = New-Object System.Net.Http.MultipartFormDataContent
            $form.Add($content, 'file', $file)
            $uploaded += Invoke-Api $Session 'POST' "/api/v1/requests/$($request.id)/documents" $form
        }
    }

    if ($uploaded.Count -eq 0) { Write-Ok 'the sample documents are already there'; return }

    $deadline = (Get-Date).AddMinutes(10)
    foreach ($document in $uploaded) {
        do {
            Start-Sleep -Milliseconds 500
            $current = Invoke-Api $Session 'GET' "/api/v1/documents/$($document.id)"
            if ((Get-Date) -gt $deadline) {
                Write-Note 'Some sample documents are still being processed. They appear when they are ready.'
                return
            }
        } while ($current.status -in @('Uploaded', 'Processing'))

        if ($current.status -eq 'Failed') { Write-Note "$($current.fileName): $($current.failureReason)" }
        elseif ($current.aiIncomplete) { Write-Note "$($current.fileName): ready, but the AI could not check every page. The review screen says which." }
        else { Write-Ok "$($current.fileName) is ready for review" }
    }
}

$application = $null
try {
    Write-Step 'Checking the prerequisites'
    Test-Prerequisites

    Write-Step 'Choosing the AI detector'
    $provider = Select-AiProvider

    Write-Step 'Building (the first time takes a few minutes)'
    Build-Application

    Write-Step 'Preparing the demo accounts and the database'
    $staffPassword = Get-DemoPassword 'StaffPassword'
    $supervisorPassword = Get-DemoPassword 'SupervisorPassword'
    $application = Start-Application $provider $staffPassword $supervisorPassword
    $session = Connect-Staff $staffPassword
    Write-Ok 'the database is up to date and the demo account can sign in'

    if (-not $NoSamples) {
        Write-Step 'Adding the sample documents'
        Add-Samples $session
    }

    Write-Host "`nThe application is ready: $appUrl" -ForegroundColor Green
    Write-Host "   AI detection: $($provider.Label)"
    if ($env:CI) { Write-Host '   Demo passwords: not shown in CI logs' }
    else {
        Write-Host "   Staff:        staff@demo.test        $staffPassword"
        Write-Host "   Supervisor:   supervisor@demo.test   $supervisorPassword"
    }
    Write-Host '   Use synthetic data only. Suggestions are not legal advice.'

    if (-not $SetupOnly) {
        if (-not $NoBrowser) { Start-Process $appUrl }
        Write-Host "`nPress Ctrl+C to stop. Run this script again to start it later."
        $application.WaitForExit()
    }
}
catch [System.OperationCanceledException] {
    Write-Host "`nSetup stopped: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
finally {
    if ($application -and -not $application.HasExited) {
        $application.Kill()
        $application.WaitForExit()
    }
}
