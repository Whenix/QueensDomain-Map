#requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param([ValidateNotNullOrEmpty()][string]$GameDir, [switch]$Update)

$ErrorActionPreference = 'Stop'
$game = 'QueensDomain-Win64-Shipping'
$full = !$Update -and [IO.Directory]::Exists("$PSScriptRoot\Win64")
$action = if ($Update) { '更新' } else { '安装' }
$repo = 'Whenix/QueensDomain-Map'
$releases = "https://github.com/$repo/releases"
$nl = [Environment]::NewLine
$interactive = !$PSBoundParameters.ContainsKey('GameDir')
trap {
    if (!$interactive) { throw $_.Exception }
    Write-Host $_.Exception.Message -ForegroundColor Yellow
    if ($Update) { Write-Host "手动下载和安装说明见 $releases/latest" }
    else { Write-Host '如需手动安装，请打开同一目录里的「安装说明.txt」。' }
    exit 1
}

function Find-GameFolder([string]$Folder) {
    if (!$Folder) { return }
    foreach ($suffix in 'QueensDomain\Binaries\Win64','Binaries\Win64','Win64','') {
        $path = [IO.Path]::Combine($Folder,$suffix)
        if ([IO.File]::Exists("$path\$game.exe")) {
            return (Get-Item -LiteralPath $path).FullName
        }
    }
}

function Find-SteamGame {
    $steam = [Microsoft.Win32.Registry]::GetValue('HKEY_CURRENT_USER\Software\Valve\Steam','SteamPath',$null)
    if (!$steam) { return }
    $vdf = "$steam\steamapps\libraryfolders.vdf"
    $libraries = @($steam)
    if ([IO.File]::Exists($vdf)) {
        foreach ($match in [regex]::Matches([IO.File]::ReadAllText($vdf),'"path"\s+"([^"]+)"')) {
            $libraries += $match.Groups[1].Value.Replace('\\','\')
        }
    }
    foreach ($library in $libraries) {
        $folder = Find-GameFolder "$library\steamapps\common\QueensDomain"
        if ($folder) { return $folder }
    }
}

function Select-GameFolder {
    Add-Type -AssemblyName System.Windows.Forms
    $folder = Find-SteamGame
    $picker = [Windows.Forms.FolderBrowserDialog]::new()
    $picker.Description = '请选择 Steam 中「浏览本地文件」打开的《女王魔域》文件夹，也可以选择游戏的 Win64。'
    $picker.ShowNewFolderButton = $false
    try {
        while ($true) {
            if ($folder) {
                if ($Update) {
                    $message = "要检查并更新这里的 QueensMap 吗？$nl$nl$folder$nl$nl"
                    $message += '有新版本时，会从 GitHub 下载并自动更新。替换前会备份旧文件。'
                } else {
                    $message = "将 QueensMap 安装到以下目录吗？$nl$nl$folder$nl$nl"
                    $message += '已有 UE4SS 会保留，需要替换的文件会先备份。'
                }
                $message += "${nl}选「否」手动选择目录，选「取消」退出。"
                $answer = [Windows.Forms.MessageBox]::Show($message,"$action QueensMap",'YesNoCancel','Question')
                if ($answer -eq 'Yes') { return $folder }
                if ($answer -eq 'Cancel') { return }
            }
            if ($picker.ShowDialog() -ne 'OK') { return }
            $folder = Find-GameFolder $picker.SelectedPath
            if (!$folder) {
                [void][Windows.Forms.MessageBox]::Show("这里找不到 $game.exe。请选择游戏目录。","$action QueensMap")
            }
        }
    } finally { $picker.Dispose() }
}

# Only fixed package paths may be written. Do not follow a link into another mod or game.
function Get-TargetPath([string]$Relative) {
    $path = $win64
    foreach ($part in $Relative.Split('\')) {
        if (!$part -or $part -eq '..' -or $part -match '[:/]') { throw "无效路径 $Relative" }
        $path = [IO.Path]::Combine($path,$part)
        if ((Test-Path -LiteralPath $path) -and
            ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)) {
            throw "发现链接，已停止$action。请手动检查 $path"
        }
    }
    return $path
}

function Add-InstallFile([string]$Relative,[string]$Source) {
    $target = Get-TargetPath $Relative
    if (![IO.File]::Exists($Source) -or ((Get-Item -LiteralPath $Source).Length -eq 0 -and
        $Relative -notlike '*\enabled.txt')) {
        throw "缺少有效的 $Relative，请重新下载并全部解压。"
    }
    $data = [IO.File]::ReadAllBytes($Source)
    if ([IO.File]::Exists($target) -and
        [Linq.Enumerable]::SequenceEqual($data,[IO.File]::ReadAllBytes($target))) { return }
    $changes[$Relative] = $data
}

function Assert-GameClosed {
    if (Get-Process -Name $game,'QueensMap' -ErrorAction SilentlyContinue) {
        throw "请先退出《女王魔域》和 QueensMap，再双击一键$action。"
    }
}

function Get-MapVersion([string]$Path) {
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($Path)
    if ($info.ProductName -ne 'QueensDomain-Map' -or $info.FileVersion -notmatch '^\d+\.\d+\.\d+\.\d+$') {
        throw '无法确认 QueensMap.exe 的版本，已停止更新。'
    }
    return [version]$info.FileVersion
}

function Add-UpdateFiles([IO.Stream]$Stream,[version]$Latest) {
    Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipArchive]::new($Stream,[IO.Compression.ZipArchiveMode]::Read)
    try {
        # Ignore bundled installers and activation flags. Commit the version-bearing EXE last.
        foreach ($file in 'scripts\main.lua','QueensMap.exe') {
            $entryName = 'QueensMap/' + $file.Replace('\','/')
            $entries = @($zip.Entries | Where-Object { $_.FullName -ceq $entryName })
            if ($entries.Count -ne 1 -or $entries[0].Length -le 0 -or $entries[0].Length -gt 10MB) {
                throw "压缩包里的 $entryName 缺失、重复或大小异常，已停止更新。"
            }
            $temp = [IO.Path]::GetTempFileName()
            try {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entries[0],$temp,$true)
                if ($file -eq 'QueensMap.exe' -and (Get-MapVersion $temp) -ne $Latest) {
                    throw '压缩包里的地图程序与发布版本不符，已停止更新。'
                }
                Add-InstallFile "$mod\$file" $temp
            } finally { [IO.File]::Delete($temp) }
        }
    } finally { $zip.Dispose() }
}

function Add-OnlineUpdate {
    $exe = Get-TargetPath "$mod\QueensMap.exe"
    if (![IO.File]::Exists($exe)) { throw '这里还没有 QueensMap。请确认游戏目录，首次安装请使用一键安装。' }
    $current = Get-MapVersion $exe
    Write-Host "当前版本 $($current.ToString(3))，正在从 GitHub 检查更新…"
    $ProgressPreference = 'SilentlyContinue'
    try {
        $api = "https://api.github.com/repos/$repo/releases/latest"
        $release = Invoke-RestMethod -Uri $api -UseBasicParsing -UserAgent 'QueensMap-Updater' -MaximumRedirection 0 -TimeoutSec 20
    } catch { throw '暂时无法从 GitHub 获取版本信息。请检查网络，稍后再试。' }
    if ($release.draft -ne $false -or $release.prerelease -ne $false -or
        $release.tag_name -cnotmatch '^v([0-9]+\.[0-9]+\.[0-9]+)$') {
        throw '无法确认最新正式版的版本号，已停止更新。'
    }
    $number = $Matches[1]
    $latest = [version]"$number.0"
    if ($current -eq $latest) { Write-Host "已是最新版本 $number，无需更新。"; return }
    if ($current -gt $latest) { Write-Host "本地版本比 GitHub 上的 $number 更新，已保留本地版本。"; return }

    $name = "QueensMap-$number-Plugin.zip"
    $url = "$releases/download/v$number/$name"
    $assets = @($release.assets | Where-Object { $_.name -ceq $name })
    if ($assets.Count -ne 1 -or $assets[0].state -ne 'uploaded' -or
        $assets[0].browser_download_url -cne $url -or $assets[0].digest -notmatch '^sha256:[0-9a-f]{64}$' -or
        $assets[0].size -le 0 -or $assets[0].size -gt 10MB) {
        throw "找不到可验证的 $name，请稍后再试。"
    }
    Write-Host "正在下载 QueensMap $number 仅插件版…"
    try {
        $stream = (Invoke-WebRequest -Uri $url -UseBasicParsing -UserAgent 'QueensMap-Updater' -TimeoutSec 60).RawContentStream
    } catch { throw '下载失败。请检查网络，稍后再试。' }
    try {
        $stream.Position = 0
        if ($stream.Length -ne $assets[0].size -or
            "sha256:$((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash)" -ne $assets[0].digest) {
            throw '下载文件校验失败，原文件未改动。请稍后重试。'
        }
        $stream.Position = 0
        Add-UpdateFiles $stream $latest
    } finally { $stream.Dispose() }
    Assert-GameClosed
    if ((Get-MapVersion $exe) -ne $current) { throw '下载期间本地版本已变动，请重新检查更新。' }
    return $number
}

function Enable-QueensMap {
    $relative = 'ue4ss\Mods\mods.txt'
    $file = Get-TargetPath $relative
    if (![IO.File]::Exists($file)) { return }
    # Replace ASCII bytes only. Preserve the BOM, comments, encoding and other mods.
    $encoding = [Text.Encoding]::GetEncoding(28591)
    $text = $encoding.GetString([IO.File]::ReadAllBytes($file))
    if ($text.Contains([char]0)) { throw '无法识别 mods.txt 的编码，请按说明手动安装。' }
    $bom = $encoding.GetString([Text.Encoding]::UTF8.GetPreamble())
    if ($text.StartsWith($bom,[StringComparison]::Ordinal)) { $text = $text.Substring(3) } else { $bom = '' }
    $setting = [regex]'(?im)^([ \t]*QueensMap[ \t]*:[ \t]*)[01]\b'
    if ($setting.IsMatch($text)) {
        $updated = $setting.Replace($text,'${1}1')
    } else {
        $updated = "QueensMap : 1$nl$text"
    }
    if ($updated -cne $text) { $changes[$relative] = $encoding.GetBytes($bom+$updated) }
}

if (!$interactive) {
    $win64 = Find-GameFolder $GameDir
    if (!$win64) { throw "找不到 $game.exe，请检查游戏目录。" }
} else {
    $win64 = Select-GameFolder
    if (!$win64) { Write-Host "已取消$action。"; return }
}

Assert-GameClosed
$changes = [ordered]@{}
$mod = 'ue4ss\Mods\QueensMap'
$helper = 'ue4ss\Mods\shared\UEHelpers\UEHelpers.lua'
$existing = [IO.File]::Exists((Get-TargetPath 'ue4ss\UE4SS.dll'))
if (!$existing) {
    if ((Test-Path -LiteralPath "$win64\dwmapi.dll") -or (Test-Path -LiteralPath "$win64\ue4ss")) {
        throw '检测到其他加载器或不完整的 UE4SS。已保留原文件，请检查 Win64 后按说明手动安装。'
    }
    if (!$full) { throw '没有找到 UE4SS，请下载全整合版。' }
    foreach ($name in 'ue4ss\UE4SS.dll','ue4ss\UE4SS-settings.ini','ue4ss\LICENSE',
            'ue4ss\UE4SS_SDK_Backends\UE4SS.json','ue4ss\Mods\mods.txt') {
        Add-InstallFile $name "$PSScriptRoot\Win64\$name"
    }
} elseif (!$Update) {
    Enable-QueensMap
}
if (![IO.File]::Exists((Get-TargetPath $helper))) {
    if (!$full) { throw '缺少 UEHelpers，请使用全整合版补齐。已有的 UE4SS 和其他模组会保留。' }
    Add-InstallFile $helper "$PSScriptRoot\Win64\$helper"
}
if ($Update) {
    $version = Add-OnlineUpdate
    if (!$version) { return }
} else {
    $source = if ($full) { "$PSScriptRoot\Win64\$mod" } else { "$PSScriptRoot\QueensMap" }
    foreach ($name in 'QueensMap.exe','enabled.txt','scripts\main.lua') {
        Add-InstallFile "$mod\$name" "$source\$name"
    }
    if (!$existing) { Add-InstallFile 'dwmapi.dll' "$PSScriptRoot\Win64\dwmapi.dll" }
}
if (!$changes.Count) { Write-Host '已安装这一版 QueensMap，无需重复安装。'; return }
if (!$PSCmdlet.ShouldProcess($win64,"$action QueensMap，共 $($changes.Count) 个文件")) { return }

# Stage each file beside its destination. ReplaceFile keeps the original in the backup.
$id = [guid]::NewGuid().ToString('N')
$backup = Get-TargetPath "QueensMap-backups\$(Get-Date -Format yyyyMMdd-HHmmss)-$($id.Substring(0,8))"
$done = [Collections.Stack]::new()
$created = [Collections.Generic.List[string]]::new()
try {
    foreach ($relative in $changes.Keys) {
        $target = Get-TargetPath $relative
        $parent = [IO.Path]::GetDirectoryName($target)
        $dir = $parent
        while ($dir -and $dir -ne $win64 -and ![IO.Directory]::Exists($dir)) {
            $created.Add($dir)
            $dir = [IO.Path]::GetDirectoryName($dir)
        }
        [void][IO.Directory]::CreateDirectory($parent)
        $temp = "$target.$id.tmp"
        $stream = [IO.File]::Open($temp,'CreateNew','Write','None')
        try {
            try { $stream.Write($changes[$relative],0,$changes[$relative].Length) } finally { $stream.Dispose() }
            if ([IO.File]::Exists($target)) {
                $old = "$backup\$relative"
                [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($old))
                [IO.File]::Replace($temp,$target,$old)
            } else {
                [IO.File]::Move($temp,$target)
            }
            $done.Push($relative)
        } finally {
            if ([IO.File]::Exists($temp)) { Remove-Item -LiteralPath $temp -Force }
        }
    }
} catch {
    $reason = $_.Exception.Message
    while ($done.Count) {
        $relative = $done.Pop()
        $target = Get-TargetPath $relative
        $old = "$backup\$relative"
        try {
            if ([IO.File]::Exists($old)) { [IO.File]::Copy($old,$target,$true) }
            else { Remove-Item -LiteralPath $target -Force }
        } catch { Write-Warning "无法还原 $target，请检查 $backup" }
    }
    foreach ($dir in ($created | Sort-Object Length -Descending)) {
        if ($dir.StartsWith("$win64\",[StringComparison]::OrdinalIgnoreCase) -and
            [IO.Directory]::Exists($dir) -and ![IO.Directory]::GetFileSystemEntries($dir).Length) {
            [IO.Directory]::Delete($dir)
        }
    }
    throw "${action}失败，已尝试还原。请退出游戏并检查目录权限。$nl$reason"
}
if ([IO.Directory]::Exists($backup)) { Write-Host "原文件备份在 $backup" }
if ($Update) { Write-Host "已更新到 QueensMap $version，可以启动游戏了。" }
else { Write-Host '安装完成。启动游戏并读档，按 M 打开大地图。' }
