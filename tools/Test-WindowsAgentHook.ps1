# Run with PowerShell 7 after building Island.App for win-x64. Uses only a temporary agent directory.
param([string]$App = "$PSScriptRoot/../src/Island.App/bin/Release/net10.0-windows10.0.19041.0/win-x64/Island.dll")
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $App).Path)
$folder = Join-Path ([IO.Path]::GetTempPath()) ("Island Hook 测试 " + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $folder
function Assert-Hook($condition, $message) { if (!$condition) { throw $message } }
function Invoke-Manager($method, [object[]]$values = @()) {
    $manager.GetType().GetMethod($method,[Reflection.BindingFlags]'NonPublic,Instance').Invoke($manager,$values)
}
function Start-Hook($source, $payload, [switch]$Paseo) {
    $info = [Diagnostics.ProcessStartInfo]::new($exe,$source)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $info.RedirectStandardOutput = $true
    $info.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    if ($Paseo) {
        $null = $info.Environment.Remove('ORCA_PANE_KEY')
        $null = $info.Environment.Remove('ORCA_AGENT_PANE')
        $info.Environment['PASEO_AGENT_ID'] = 'test-agent'
    } else { $info.Environment['ORCA_PANE_KEY'] = 'test-pane' }
    $proc = [Diagnostics.Process]::Start($info)
    $proc.StandardInput.WriteLine(($payload | ConvertTo-Json -Compress -Depth 10))
    $proc.StandardInput.Close()
    return $proc
}
function Read-HookEvent {
    $deadline = [datetime]::UtcNow.AddSeconds(8)
    do {
        $file = Get-ChildItem -LiteralPath $folder -Filter '*.event' | Select-Object -First 1
        if ($file) {
            $item = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json
            Remove-Item -LiteralPath $file.FullName
            return $item
        }
        Start-Sleep -Milliseconds 30
    } while ([datetime]::UtcNow -lt $deadline)
    throw 'No hook event'
}
try {
    $manager = $assembly.GetType('Island.App.UI.WindowsAgentHooks').GetConstructors(52)[0].Invoke(@([string]$folder))
    $exe = Join-Path $folder 'Island.AgentHook.exe'
    Invoke-Manager Deploy
    $errorText = (Invoke-Manager ProbeAsync).GetAwaiter().GetResult()
    Assert-Hook (!$errorText -and !(Get-ChildItem $folder -Filter '*.event')) "Failed self-test: $errorText"
    foreach ($source in 'Claude','Qwen','Codex') {
        $file = "$source.json"
        $path = Join-Path $folder $file
        $ctor = $assembly.GetType('Island.App.UI.AgentTool').GetConstructors(52) | Where-Object { $_.GetParameters().Length -eq 7 }
        $tool = $ctor.Invoke(@($source,$source,[string]$folder,'prompt','tool',$file,[string[]]@('UserPromptSubmit','Stop','PermissionRequest','PreToolUse')))
        $old = 'powershell.exe -NoProfile -File "' + (Join-Path $folder 'agent-hook.ps1') + '" ' + $source
        Invoke-Manager Configure @($tool,$false)
        Assert-Hook (!(Test-Path $path)) 'Migration installed an unconfigured agent'
        $other = @{ type='command';command='another-plugin agent-hook.ps1' }
        $entry = @{ type='command';command=$old;timeout=70 }
        @{custom=42;hooks=@{UserPromptSubmit=@(@{hooks=@($other,$entry,$entry)})}} |
            ConvertTo-Json -Depth 10 | Set-Content $path
        Invoke-Manager Configure @($tool,$false)
        $json = Get-Content $path -Raw | ConvertFrom-Json
        $commands = $json.hooks.UserPromptSubmit[0].hooks
        Assert-Hook ($json.custom -eq 42 -and $commands.Count -eq 2 -and !$json.hooks.Stop -and
            $commands[0].command -eq $other.command -and $commands[1].command -eq ('"'+$exe+'" '+$source)) 'Migration damaged existing configuration'
        Invoke-Manager Configure @($tool,$true)
        Invoke-Manager Configure @($tool,$true)
        Assert-Hook ((Invoke-Manager Status @($tool)) -eq '已安装钩子' -and
            @(Get-ChildItem $folder -Filter "$file.*.bak").Count -eq 2) 'Repair not idempotent'
        foreach ($event in 'UserPromptSubmit','Stop','PreToolUse') {
            $proc = Start-Hook $source @{session_id='sample';hook_event_name=$event;cwd='D:\项目';prompt='中文测试';tool_name='AskUserQuestion'
                tool_input=@{questions=@(@{question='请选择'})};last_assistant_message="完成`n✓"}
            $item = Read-HookEvent
            Assert-Hook ($proc.WaitForExit(5000) -and $proc.ExitCode -eq 0 -and $item.WindowKey -eq 'orca:test-pane' -and
                $item.Source -eq $source -and $item.Id -eq 'sample') 'Wrong event identity'
            if ($event -eq 'UserPromptSubmit') { Assert-Hook ($item.State -eq '运行中' -and $item.Title -eq '项目 · 中文测试') 'Start' }
            if ($event -eq 'Stop') { Assert-Hook ($item.State -eq '已完成' -and $item.ReplyMarker -eq '✓') 'Stop' }
            if ($event -eq 'PreToolUse') { Assert-Hook ($item.State -eq '等待回答' -and $item.Detail -eq '请选择' -and !$item.Request) 'Question' }
        }
        $proc = Start-Hook $source @{session_id='sample';hook_event_name='UserPromptSubmit';prompt='hello'} -Paseo
        $item = Read-HookEvent
        Assert-Hook ($proc.WaitForExit(5000) -and $proc.ExitCode -eq 0 -and $item.WindowKey -eq 'paseo:test-agent') 'Paseo identity'
        "$source migration and events passed"
    }
    $payload = @{session_id='sample';hook_event_name='PermissionRequest';tool_name='example';tool_input=@{arg='abc'}}
    $proc = Start-Hook Claude $payload
    Assert-Hook (!(Read-HookEvent).Request -and $proc.WaitForExit(5000) -and !$proc.StandardOutput.ReadToEnd()) 'Offline fallback'
    [IO.File]::WriteAllText("$folder/approval",'Claude')
    foreach ($decision in 'allow','deny','terminal','oversized') {
        if ($decision -eq 'oversized') { $payload.tool_input.arg='x'*33000 }
        [IO.File]::WriteAllText("$folder/heartbeat",'')
        $proc = Start-Hook Claude $payload
        $item = Read-HookEvent
        Assert-Hook ($item.Request -and (Test-Path "$folder/$($item.Request).pending")) 'Missing pending approval'
        [IO.File]::WriteAllText("$folder/$($item.Request).reply",$(if ($decision -eq 'oversized') {'allow'} else {$decision}))
        Assert-Hook ($proc.WaitForExit(5000)) 'Reply timeout'
        $output = $proc.StandardOutput.ReadToEnd()
        if ($decision -in 'allow','deny') {
            Assert-Hook (($output | ConvertFrom-Json).hookSpecificOutput.decision.behavior -eq $decision) 'Approval reply'
        } else { Assert-Hook (!$output) 'Unexpected approval' }
    }
    $cases = @{
        Gemini = 'BeforeAgent','AfterAgent'
        Cursor = 'beforeSubmitPrompt','stop'
        Windsurf = 'pre_user_prompt','post_cascade_response'
        Copilot = 'userPromptSubmitted','agentStop'
        Droid = 'UserPromptSubmit','Stop'
    }
    foreach ($source in $cases.Keys) {
        $events = [string[]]$cases[$source]
        $file = "$source.json"
        $path = Join-Path $folder $file
        $tool = $ctor.Invoke(@($source,$source,[string]$folder,'','tool',$file,$events))
        '{"custom":42,"hooks":{"untouched":[]}}' | Set-Content $path
        Invoke-Manager Configure @($tool,$true)
        $before = Get-Content $path -Raw
        Invoke-Manager Configure @($tool,$true)
        $json = $before | ConvertFrom-Json
        Assert-Hook ($json.custom -eq 42 -and $before -eq (Get-Content $path -Raw) -and
            (Invoke-Manager Status @($tool)) -eq '已安装钩子') "$source install"
        foreach ($event in $events) {
            $entry = $json.hooks.$event[0]
            $arg = $source
            $payload = @{session_id='test';hook_event_name=$event;prompt='测试'}
            switch ($source) {
                Copilot {
                    $arg = $entry.args -join ' '
                    $payload = @{sessionId='test';prompt='测试'}
                    Assert-Hook ($entry.exec -eq $exe) 'Copilot executable'
                }
                Windsurf { $payload = @{trajectory_id='test';agent_action_name=$event;tool_info=@{user_prompt='测试'}} }
                Cursor { $payload = @{conversation_id='test';hook_event_name=$event;prompt='测试'} }
                default { $entry = $entry.hooks[0] }
            }
            if ($source -ne 'Copilot') { Assert-Hook ($entry.command -eq ('"'+$exe+'" '+$source)) "$source command" }
            $proc = Start-Hook $arg $payload
            $item = Read-HookEvent
            Assert-Hook ($proc.WaitForExit(5000) -and $item.Source -eq $source -and $item.Id -eq 'test' -and
                !$item.Request) "$source identity"
            if ($event -eq $events[0]) { Assert-Hook ($item.State -eq '运行中' -and $item.Prompt -eq '测试') "$source start" }
            else { Assert-Hook ($item.State -eq '已完成') "$source stop" }
        }
        "$source passed"
    }
    'Approval checks passed'
}
finally {
    $root = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($folder)) -eq $root.TrimEnd('\') -and
        [IO.Path]::GetFileName($folder) -match '^Island Hook 测试 [0-9a-f]{32}$') {
        Remove-Item -LiteralPath $folder -Recurse -Force
    }
}
