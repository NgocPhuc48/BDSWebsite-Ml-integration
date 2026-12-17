param(
    [string]$PptxPath = "d:\Projects\BDSWebsite-Ml-integration-website\BDSWebsite-Ml-integration-toolsinside\BDSWebsite-Ml-integration-toolsinside\NhaTot\Baocao\Slide_BaoCao_DuAn_NhaTot_v2.pptx",
    [string]$OutDir = "C:\Users\Phongk5\.gemini\antigravity\brain\1efa3bbc-8f15-4664-9272-95eabaf0f644\scratch\slides_qa_v2"
)

$ErrorActionPreference = "Stop"
if (Test-Path $OutDir) {
    Remove-Item -Path (Join-Path $OutDir "*") -Force -ErrorAction SilentlyContinue
} else {
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
}

$wasRunning = @(Get-Process POWERPNT -ErrorAction SilentlyContinue).Count -gt 0
$ppt = New-Object -ComObject PowerPoint.Application
try {
    $pres = $ppt.Presentations.Open($PptxPath, -1, 0, 0)
    $idx = 1
    foreach ($slide in $pres.Slides) {
        $fileName = ("slide_{0:D2}.png" -f $idx)
        $target = Join-Path $OutDir $fileName
        $slide.Export($target, "PNG", 1920, 1080)
        Write-Host "Exported $fileName"
        $idx++
    }
    $pres.Close()
}
finally {
    if (-not $wasRunning -and $ppt.Presentations.Count -eq 0) {
        $ppt.Quit()
    }
    [System.Runtime.InteropServices.Marshal]::ReleaseComObject($ppt) | Out-Null
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
}
Write-Host "ALL V2 SLIDES EXPORTED SUCCESSFULLY."
