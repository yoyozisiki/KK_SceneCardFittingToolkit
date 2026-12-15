$ErrorActionPreference='Stop'
$game = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
foreach ($ref in @(
    'CharaStudio_Data/Managed/UnityEngine.dll',
    'CharaStudio_Data/Managed/UnityEngine.CoreModule.dll',
    'CharaStudio_Data/Managed/Assembly-CSharp.dll',
    'BepInEx/core/BepInEx.dll',
    'BepInEx/plugins/kk_scenecardfittingtoolkit.dll'
)) {
    $dll = [Reflection.Assembly]::LoadFrom((Join-Path $game $ref))
}
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$rules=$dll.GetType('KKPEHeightLock.HideRules')
$skin=$dll.GetType('KKPEHeightLock.SkinMaterialCache')
$scene=$dll.GetType('KKPEHeightLock.SceneTools')
function Assert-PluginMatch($type,$method,$inputName,$expected) {
 $value=$type.GetMethod($method,$flags).Invoke($null,@($inputName))
 if($value -ne $expected){throw "$method $inputName returned $value"}
}
$ini=[IO.File]::ReadAllLines((Join-Path $game 'BepInEx/config/kk_scenecardfittingtoolkit_hide_rules.ini'))
$data=$rules.GetMethod("Parse",$flags).Invoke($null,(,$ini))
$rules.GetMethod("Apply",$flags).Invoke($null,@($data))
Assert-PluginMatch $rules IsCensorName "スフィア(通常)" $true
Assert-PluginMatch $rules IsSphereName "スフィア(影)" $true
Assert-PluginMatch $rules IsSphereName "スフィア(影)2" $false
Assert-PluginMatch $rules IsCensorName "親/スフィア(通常)" $false
Assert-PluginMatch $rules IsKeepVisible "penies7" $true
Assert-PluginMatch $rules IsKeepVisible "penis7" $true
Assert-PluginMatch $skin SkinBase "cf_m_face_00.MECopy1 (Instance)" "cf_m_face"
Assert-PluginMatch $skin SkinBase "cf_m_bodyteights.MECopy1" $null
Assert-PluginMatch $scene IsLegOverlay "o_thigh_L" $true
Assert-PluginMatch $scene IsLegOverlay "DoNotEidt_cf_m_body" $true
Assert-PluginMatch $scene IsLegOverlay "o_thigh_L_socks" $false
Assert-PluginMatch $scene IsModMap "P-MODMAP(Clone)" $true
Assert-PluginMatch $scene IsModMap "Other P-MODMAP" $false
$source = $rules.GetProperty("DefaultFileText",$flags).GetValue($null)
$lines = [string[]]($source.Split([char]10) + @("[Item]","glob = helper_*_?","glob = [abc].*"))
$data = $rules.GetMethod("Parse",$flags).Invoke($null,(,$lines))
$rules.GetMethod("Apply",$flags).Invoke($null,@($data))
Assert-PluginMatch $rules IsItem "Helper_A_1" $true
Assert-PluginMatch $rules IsItem "helper__1" $true
Assert-PluginMatch $rules IsItem "helper_a_12" $false
Assert-PluginMatch $rules IsItem "[abc]." $true
Assert-PluginMatch $rules IsItem "abc." $false
Assert-PluginMatch $rules IsSphereName "スフィア(影)" $true
'19 matching checks passed'
