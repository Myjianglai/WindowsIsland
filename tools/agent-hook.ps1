param([ValidateSet('Claude', 'Codex', 'Qwen')][string]$Source)
$ErrorActionPreference = 'Stop'
$pending = $null
$reply = $null
function Test-IslandApproval {
    $age = ([DateTime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($heartbeat)).TotalSeconds
    return $age -ge 0 -and $age -lt 5 -and (Test-Path -LiteralPath $approval -PathType Leaf) -and
        $Source -in ([IO.File]::ReadAllText($approval) -split ',')
}
try {
    [Console]::InputEncoding = [Text.Encoding]::UTF8
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
    if (!$payload.session_id) { return }
    $folder = $PSScriptRoot
    $request = ''
    $detail = ''
    $detailOmitted = $false
    $title = ''
    $project = if ($payload.cwd) { Split-Path -Leaf $payload.cwd } else { $Source }
    $session = [string]$payload.session_id
    $transcriptPath = [string]$payload.transcript_path
    $transcript = [IO.Path]::GetFileNameWithoutExtension($transcriptPath)
    if ($transcript -match '([0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12})$') { $session = $Matches[1] }
    switch ($payload.hook_event_name) {
        'UserPromptSubmit' {
            $state = '运行中'
            $prompt = [string]$payload.prompt
            if ($prompt -match '(?s)^\s*# Files mentioned by the user:.*?## My request:\s*(.*)$') { $prompt = $Matches[1] }
            $prompt = ($prompt -replace '\s+', ' ').Trim()
            $prompt = $prompt.Substring(0, [Math]::Min(240, $prompt.Length))
            $title = "$project · $($prompt.Substring(0, [Math]::Min(32, $prompt.Length)))"
        }
        'Stop' { $state = '已完成' }
        'StopFailure' { $state = '出错' }
        'Interrupt' { $state = '已中断' }
        'PreCompact' { $state = '压缩上下文' }
        'PreToolUse' {
            if ($payload.tool_name -notin @('AskUserQuestion', 'request_user_input', 'ask_user_question')) { return }
            $state = '等待回答'
            $detail = '请在原会话查看并回答 Agent 的问题。'
        }
        'PermissionRequest' {
            $state = '待确认'
            $approval = Join-Path $folder 'approval'
            $heartbeat = Join-Path $folder 'heartbeat'
            if ($payload.tool_name -in @('AskUserQuestion', 'request_user_input', 'ask_user_question')) {
                $state = '等待回答'
                $detail = '请在原会话查看并回答 Agent 的问题。'
            } elseif ($payload.tool_name -and $payload.PSObject.Properties['tool_input'] -and (Test-IslandApproval)) {
                $request = [Guid]::NewGuid().ToString('N')
                $detail = "$($payload.tool_name) · $($payload.cwd)`n$(ConvertTo-Json -InputObject $payload.tool_input -Depth 100 -WarningAction SilentlyContinue)"
                if ($detail.Length -gt 32768) {
                    $detailOmitted = $true
                    $detail = "$($payload.tool_name) · $($payload.cwd)`n参数过长。请在原应用查看完整请求。"
                }
            }
        }
        default { return }
    }
    if ($state -eq '等待回答') {
        $questions = @($payload.tool_input.questions | ForEach-Object { [string]$_.question } |
            Where-Object { $_ } | Select-Object -First 8)
        if ($questions.Count -gt 0) {
            $detail = $questions -join "`n"
            if ($detail.Length -gt 4096) { $detail = $detail.Substring(0, 4096) + '…' }
        }
    }
    $hostProcess = $null
    $sessionProcess = $null
    try {
        $ancestry = @{}
        Get-CimInstance Win32_Process -Property ProcessId,ParentProcessId,Name,ExecutablePath | ForEach-Object {
            $ancestry[[int]$_.ProcessId] = $_
        }
        $ancestor = $ancestry[$PID]
        for ($depth = 0; $ancestor -and $depth -lt 15; $depth++) {
            if ($Source -eq 'Claude' -and !$sessionProcess -and
                ($ancestor.Name -eq 'claude.exe' -or $ancestor.Name -eq 'node.exe')) { $sessionProcess = $ancestor }
            if ($ancestor.Name -match '^(orca|WindowsTerminal|wezterm-gui|Code|Cursor|Windsurf|Trae|powershell|pwsh|cmd)\.exe$' -and
                [int]$ancestor.ProcessId -ne $PID -and (!$hostProcess -or $ancestor.Name -match '^(orca|WindowsTerminal|wezterm-gui|Code|Cursor|Windsurf|Trae)\.exe$')) {
                $hostProcess = $ancestor
                if ($ancestor.Name -eq 'orca.exe') { break }
            }
            $ancestor = $ancestry[[int]$ancestor.ParentProcessId]
        }
    } catch {}
    $orcaPane = if ($env:ORCA_PANE_KEY) { $env:ORCA_PANE_KEY } else { $env:ORCA_AGENT_PANE }
    $windowKey = if ($orcaPane) {
        "orca:$orcaPane"
    } elseif ($hostProcess -and $env:WT_SESSION -and $hostProcess.Name -ne 'orca.exe') {
        "terminal:$env:WT_SESSION"
    } elseif ($hostProcess.Name -eq 'orca.exe' -and $sessionProcess) {
        "orca:$($sessionProcess.ProcessId)"
    }
    $hostPath = $hostProcess.ExecutablePath
    $hostPid = [int]$hostProcess.ProcessId
    if ($orcaPane -and $hostProcess.Name -ne 'orca.exe') {
        $orcaApp = Get-Process Orca -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
        $hostPath = if ($orcaApp.Path) { $orcaApp.Path } else { Join-Path $env:LOCALAPPDATA 'Programs/orca/Orca.exe' }
        $hostPid = [int]$orcaApp.Id
    }
    $model = if ($payload.model -is [string]) { $payload.model } elseif ($payload.model.id) {
        [string]$payload.model.id
    } elseif ($payload.model.display_name) { [string]$payload.model.display_name }
    $effort = [string]$payload.effort
    $permission = [string]$payload.permission_mode
    if ($Source -eq 'Codex' -and $transcriptPath -and (Test-Path -LiteralPath $transcriptPath -PathType Leaf)) {
        try {
            $lines = @(Get-Content -LiteralPath $transcriptPath -Encoding UTF8 -Tail 200)
            for ($i = $lines.Count - 1; $i -ge 0; $i--) {
                if ($lines[$i] -notmatch '"type"\s*:\s*"turn_context"') { continue }
                $entry = $lines[$i] | ConvertFrom-Json
                if ($entry.type -ne 'turn_context') { continue }
                $context = $entry.payload
                if (!$model) { $model = [string]$context.model }
                if (!$effort) { $effort = [string]$context.effort }
                if ($context.approval_policy -is [string]) { $permission = $context.approval_policy }
                break
            }
        } catch {}
    }
    $rawAnswer = ([string]$payload.last_assistant_message).TrimEnd()
    $answer = $rawAnswer.TrimStart()
    if ($answer.Length -gt 16384) {
        $limit = if ([char]::IsHighSurrogate($answer[16383])) { 16383 } else { 16384 }
        $answer = $answer.Substring(0, $limit) + "`n…"
    }
    $id = [Guid]::NewGuid().ToString('N')
    if ($request -and !(Test-IslandApproval)) { $request = ''; $detail = '' }
    if ($request) {
        $pending = Join-Path $folder "$request.pending"
        $reply = Join-Path $folder "$request.reply"
        [IO.File]::WriteAllBytes($pending, [byte[]]@())
    }
    $data = @{ Id = $session; Source = $Source; Title = $title; State = $state
        Detail = $detail; Request = $request; Time = [DateTimeOffset]::UtcNow.ToString('o')
        ApprovalVersion = 1; ApprovalDetailOmitted = $detailOmitted; HookEvent = [string]$payload.hook_event_name
        Model = [string]$model; Effort = $effort; Permission = $permission; TranscriptPath = $transcriptPath
        Tool = [string]$payload.tool_name; Prompt = [string]$prompt; Workspace = [string]$payload.cwd
        WindowKey = [string]$windowKey; HostPath = [string]$hostPath; HostPid = $hostPid
        Answer = $answer; ReplyMarker = if ($rawAnswer -match '(?:^|\r?\n)\s*([↩…✓])$') { $Matches[1] } else { '' } }
    $temp = Join-Path $folder "$id.tmp"
    [IO.File]::WriteAllText($temp, ($data | ConvertTo-Json -Compress))
    [IO.File]::Move($temp, (Join-Path $folder "$id.event"))
    if (!$request) { return }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 60) {
        if (!(Test-IslandApproval)) { return }
        if (Test-Path -LiteralPath $reply) {
            $decision = [IO.File]::ReadAllText($reply)
            if ($decision -eq 'deny' -or ($decision -eq 'allow' -and !$detailOmitted)) {
                $result = @{ behavior = $decision }
                if ($decision -eq 'deny') { $result.message = 'User denied the command in Windows Island.' }
                @{ hookSpecificOutput = @{ hookEventName = 'PermissionRequest'; decision = $result } } |
                    ConvertTo-Json -Depth 4 -Compress
            }
            return
        }
        Start-Sleep -Milliseconds 200
    }
} catch {
    # An unavailable island leaves the original tool permission flow in control.
    exit 0
} finally {
    if ($pending) { Remove-Item -LiteralPath $pending -ErrorAction SilentlyContinue }
    if ($reply) { Remove-Item -LiteralPath $reply -ErrorAction SilentlyContinue }
}
