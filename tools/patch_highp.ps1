# Makes the pixel shaders of the Android world effects use full (32 bit) float precision.
#
# MojoShader (MonoGame's HLSL -> GLSL ES translator) writes "precision mediump float;" at the top of every pixel shader, which on
# Adreno means 16 bit floats. The software depth (packDepth/unpackDepth: 3 bytes of depth in RGB), the depth comparisons and the
# interpolated screen positions of the world shaders need more than that: with 16 bits the depth is quantized, so Sims/objects flicker
# in and out of the floor depending on where they are on screen, and the grass noise breaks far from the origin.
#
# The patch replaces the word "mediump" by "highp  " (same length, so the xnb structure is untouched) in the "precision ... float;" lines.
# Run it after every recompilation of these .fx files with mgcb (see ANDROID_PORT_NOTES.md):
#   powershell -File tools\patch_highp.ps1
param([string[]]$Effects = @("2DWorldBatchiOS.xnb", "GrassShaderiOS.xnb", "VitaboyiOS.xnb", "RCObjectiOS.xnb", "LightMap2D.xnb", "ParticleShader.xnb"))
$dir = Join-Path $PSScriptRoot "..\FreeSO\TSOClient\tso.content\Content\Android\Effects"
$latin1 = [System.Text.Encoding]::GetEncoding(28591) # byte <-> char 1:1, so the binary stays intact
foreach ($name in $Effects) {
    $path = Join-Path $dir $name
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $text = $latin1.GetString($bytes)
    $count = ([regex]::Matches($text, "precision mediump float;")).Count
    if ($count -eq 0) { "{0}: nothing to patch (already highp?)" -f $name; continue }
    $patched = $text.Replace("precision mediump float;", "precision highp   float;")
    $out = $latin1.GetBytes($patched)
    if ($out.Length -ne $bytes.Length) { throw "length changed for $name" }
    [System.IO.File]::WriteAllBytes($path, $out)
    "{0}: {1} pixel shader precision statements -> highp" -f $name, $count
}

