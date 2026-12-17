# Fase 14.2: mede do mesmo jeito cada janela (app C#, WPF mínima, egui, Slint).
# Para cada execução: tempo até existir uma janela VISÍVEL do processo com pelo menos 200x200 px (EnumWindows;
# o MainWindowHandle não serve, porque no egui e no Slint ele aponta para uma janela auxiliar escondida do winit),
# memória depois de 3 s parada (conjunto de trabalho e bytes privados) e, no fim, encerra SÓ o processo que este
# script abriu (pelo PID).
# Uso: . .\bench\medir.ps1; Measure-Window -Exe <caminho> -ArgList @('...') -Runs 5
if (-not ('PocWin' -as [type])) {
    Add-Type @"
using System; using System.Runtime.InteropServices;
public static class PocWin {
    [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; }
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
    public static IntPtr VisibleWindow(int pid) {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) => {
            uint p; GetWindowThreadProcessId(h, out p);
            R r;
            if (p == (uint)pid && IsWindowVisible(h) && GetWindowRect(h, out r) && r.Rt - r.L >= 200 && r.B - r.T >= 200) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
"@
}

function Measure-Window {
    param([Parameter(Mandatory)][string]$Exe, [string[]]$ArgList = @(), [int]$Runs = 5, [int]$TimeoutMs = 30000)
    $rows = foreach ($i in 1..$Runs) {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $p = if ($ArgList.Count) { Start-Process -FilePath $Exe -ArgumentList $ArgList -PassThru } else { Start-Process -FilePath $Exe -PassThru }
        try {
            $startMs = $null
            while ($sw.ElapsedMilliseconds -lt $TimeoutMs) {
                if ([PocWin]::VisibleWindow($p.Id) -ne [IntPtr]::Zero) { $startMs = $sw.ElapsedMilliseconds; break }
                Start-Sleep -Milliseconds 5
            }
            Start-Sleep -Seconds 3
            $p.Refresh()
            [pscustomobject]@{ Run = $i; StartMs = $startMs; WorkingSetMB = [math]::Round($p.WorkingSet64 / 1MB, 1); PrivateMB = [math]::Round($p.PrivateMemorySize64 / 1MB, 1) }
        }
        finally { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force } }
        Start-Sleep -Milliseconds 500
    }
    $med = { param($xs) $s = @($xs | Sort-Object); $s[[int][math]::Floor($s.Count / 2)] }
    [pscustomobject]@{
        Exe = Split-Path $Exe -Leaf
        AberturaMsMediana = & $med ($rows.StartMs)
        AberturaMsMin = ($rows.StartMs | Measure-Object -Minimum).Minimum
        WorkingSetMBMediana = & $med ($rows.WorkingSetMB)
        PrivadoMBMediana = & $med ($rows.PrivateMB)
        Execucoes = $Runs
        SemJanela = @($rows | Where-Object { $null -eq $_.StartMs }).Count
    }
}
