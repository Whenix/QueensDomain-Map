#requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param([ValidateNotNullOrEmpty()][string]$GameDir)

$ErrorActionPreference = 'Stop'
$game = 'QueensDomain-Win64-Shipping'
$full = [IO.Directory]::Exists("$PSScriptRoot\Win64")
$nl = [Environment]::NewLine
$interactive = !$PSBoundParameters.ContainsKey('GameDir')
trap {
    if (!$interactive) { throw $_.Exception }
    Write-Host $_.Exception.Message -ForegroundColor Yellow
    Write-Host '如需手动安装，请打开同一目录里的「安装说明.txt」。'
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
                $message = "将 QueensMap 安装到以下目录吗？$nl$nl$folder$nl$nl"
                $message += "已有 UE4SS 会保留，需要替换的文件会先备份。$nl选「否」手动选择目录，选「取消」退出。"
                $answer = [Windows.Forms.MessageBox]::Show($message,'安装 QueensMap','YesNoCancel','Question')
                if ($answer -eq 'Yes') { return $folder }
                if ($answer -eq 'Cancel') { return }
            }
            if ($picker.ShowDialog() -ne 'OK') { return }
            $folder = Find-GameFolder $picker.SelectedPath
            if (!$folder) {
                [void][Windows.Forms.MessageBox]::Show("这里找不到 $game.exe。请选择游戏目录。",'安装 QueensMap')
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
            throw "发现链接，已停止安装。请手动检查 $path"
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
    if (!$win64) { Write-Host '已取消安装。'; return }
}

if (Get-Process -Name $game,'QueensMap' -ErrorAction SilentlyContinue) {
    throw '请先退出《女王魔域》和 QueensMap，再双击一键安装。'
}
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
} else {
    Enable-QueensMap
}
if (![IO.File]::Exists((Get-TargetPath $helper))) {
    if (!$full) { throw '缺少 UEHelpers，请使用全整合版补齐。已有的 UE4SS 和其他模组会保留。' }
    Add-InstallFile $helper "$PSScriptRoot\Win64\$helper"
}
$source = if ($full) { "$PSScriptRoot\Win64\$mod" } else { "$PSScriptRoot\QueensMap" }
foreach ($name in 'QueensMap.exe','enabled.txt','scripts\main.lua') {
    Add-InstallFile "$mod\$name" "$source\$name"
}
if (!$existing) { Add-InstallFile 'dwmapi.dll' "$PSScriptRoot\Win64\dwmapi.dll" }
if (!$changes.Count) { Write-Host '已安装这一版 QueensMap，无需重复安装。'; return }
if (!$PSCmdlet.ShouldProcess($win64,"安装 QueensMap，更新 $($changes.Count) 个文件")) { return }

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
    throw "安装失败，已尝试还原。请退出游戏并检查目录权限。$nl$reason"
}
if ([IO.Directory]::Exists($backup)) { Write-Host "原文件备份在 $backup" }
Write-Host '安装完成。启动游戏并读档，按 M 打开大地图。'
