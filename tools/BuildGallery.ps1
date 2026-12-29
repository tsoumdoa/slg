# Run from a fresh PowerShell 7 process after a Windows Release build.
param([string]$Rhino='C:/Program Files/Rhino 8',[string]$Destination="$PSScriptRoot/../artifacts/SyntaxGallery")
$ErrorActionPreference='Stop'
$root=[IO.Directory]::CreateDirectory($Destination).FullName
$bin="$PSScriptRoot/../Grasshopper/bin/Release/net8.0"
$gh="$Rhino/Plug-ins/Grasshopper"
foreach ($file in "$Rhino/System/RhinoCommon.dll","$Rhino/System/Eto.dll","$gh/GH_IO.dll","$gh/Grasshopper.dll","$bin/Slg.Core.dll","$bin/Slg.Grasshopper.gha") {
    [void][Reflection.Assembly]::LoadFrom($file)
}
[Grasshopper.GUI.Canvas.GH_Skin].GetMethod('LoadSkin',56).Invoke($null,@())
$editor=[Grasshopper.GUI.GH_DocumentEditor]::new()
[Grasshopper.Instances].GetField('m_docEditor',40).SetValue($null,$editor)
$cv=[Grasshopper.Instances]::ActiveCanvas
$cv.Size=[Drawing.Size]::new(1000,840)
$lib=[Slg.Geometry]::Library(1000)
$catalog=[Slg.Geometry].Assembly.GetType('Slg.LanguageReference').GetMethod('Catalog',40).Invoke($null,@())
$cards=[Collections.Generic.List[object]]::new()
function Format-Value($v) {
    if ($v -is [Slg.Tree]) {
        return ($v.Branches.Keys | ForEach-Object { "{$_} " + (Format-Value $v.Branches[$_]) }) -join '   '
    }
    if ($v -is [object[]]) { return '[' + (($v | ForEach-Object { Format-Value $_ }) -join ', ') + ']' }
    if ($v -is [double]) { return $v.ToString('0.######',[cultureinfo]::InvariantCulture) }
    if ($v -is [bool]) { return $v.ToString().ToLowerInvariant() }
    if ($v -is [string]) { return ($v | ConvertTo-Json -Compress) }
    if ($v -is [Rhino.Geometry.Point3d] -or $v -is [Rhino.Geometry.Vector3d]) {
        return '(' + ((@($v.X,$v.Y,$v.Z) | ForEach-Object {Format-Value $_}) -join ', ') + ')'
    }
    return [string]$lib['type_of'].Invoke([object[]]@($v))
}
function Add-Panel($name,$group,$help,$source,[string]$module='') {
    $code="// $name`n" + [Slg.Editing]::Format($source)
    $script=[Slg.Script]::Compile($code,$module)
    $inputs=[Collections.Generic.Dictionary[string,object]]::new()
    foreach ($socket in $script.InputNames($lib.Keys)) {
        if ($socket -ceq 'spacing') { $inputs.Add($socket,400.0) }
        else { throw "$name unexpected input $socket" }
    }
    $block=[Slg.BlockComponent]::new()
    $type=$block.GetType()
    $block.CreateAttributes()
    $type.GetField('module',36).SetValue($block,$module)
    $type.GetMethod('ApplySource',36).Invoke($block,@($code))
    $native=$name -eq 'Ellipse members' -or $code -match '\b(divide|polyline|offset|join_curves|fillet|extrude|solid_extrude|loft|sweep|planar|mesh|difference|intersection|union|cap|bounds)\('
    $result=''
    if (!$native) {
        $values=$script.RunOutputs($inputs,$lib)
        $result=($values.Keys | ForEach-Object { "$_ = " + (Format-Value $values[$_]) }) -join "`n"
        $view=$type.Assembly.GetType('Slg.GeometryPreview').GetMethod('Create').Invoke($null,(,$values))
        if ($view) {
            $type.GetField('preview',36).SetValue($block,$view)
            $type.GetField('showGeometry',36).SetValue($block,$true)
        }
    }
    $lines=$code.Split("`n")
    $columns=($lines | ForEach-Object {$_.Length} | Measure-Object -Maximum).Maximum
    $type.GetField('codeWidth',36).SetValue($block,[single][Math]::Max(310.0,52+6.6*$columns))
    $type.GetField('codeHeight',36).SetValue($block,[single](12+15*($lines.Length-1)))
    $attr=$block.Attributes
    $attr.ExpireLayout()
    $attr.PerformLayout()
    $attr.Pivot=[Drawing.PointF]::new((18-$attr.Bounds.Left),(17-$attr.Bounds.Top))
    $attr.ExpireLayout()
    $attr.PerformLayout()
    $img=[Drawing.Bitmap]::new([int](2*$attr.Bounds.Right+36),[int](2*$attr.Bounds.Bottom+34))
    $cv.Viewport.Size=$img.Size
    $cv.Viewport.set_Zoom($false,2)
    $cv.Viewport.Target=[Drawing.Point]::Empty
    $cv.Viewport.ComputeProjection()
    $g=[Drawing.Graphics]::FromImage($img)
    $stream=[IO.MemoryStream]::new()
    try {
        $cv.GetType().GetField('_graphics',36).SetValue($cv,$g)
        $cv.ValidGraphics=$true
        $g.SmoothingMode='AntiAlias'
        $g.TextRenderingHint='AntiAliasGridFit'
        $g.ScaleTransform(2,2)
        $cv.Painter.DrawBackground($cv.Viewport)
        $g.ResetTransform()
        $g.ScaleTransform(2,2)
        $attr.GetType().GetMethod('PrepareForRender',52).Invoke($attr,@($cv))
        $attr.GetType().GetMethod('RenderToCanvas',52).Invoke($attr,@($cv,[Grasshopper.GUI.Canvas.GH_CanvasChannel]::Objects))
        $img.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
        $png=[Convert]::ToBase64String($stream.ToArray())
    } finally { $stream.Dispose(); $g.Dispose(); $img.Dispose() }
    $id=('{0:d3}-' -f ($cards.Count+1))+($name.ToLowerInvariant() -replace '[^a-z0-9_]+','-').Trim('-')
    [IO.File]::WriteAllText("$root/$id.slg",$code+"`n")
    if ($module) { [IO.File]::WriteAllText("$root/$id.lib.slg",$module+"`n") }
    $cards.Add([ordered]@{name=$name;group=$group;help=$help;code=$code;module=$module;result=$result;native=$native;png=$png})
}
foreach($recipe in (Get-Content "$PSScriptRoot/Gallery.json" -Raw | ConvertFrom-Json)) {
    Add-Panel $recipe.name 'Syntax tour' $recipe.help $recipe.code $recipe.module
}
foreach($entry in $catalog) {
    $name=$entry.Name
    $code=$entry.Example
    $group=switch -Regex ($name) {
        ' members$' {
            $fields=[regex]::Matches($entry.Help,'(?m)^\.([a-z_]+) ')
            if (!$fields) { throw "Missing members for $name" }
            $body=($fields | ForEach-Object { $key=$_.Groups[1].Value
                if ($name -eq 'Brep members' -and $key -eq 'normal') { '  normal: first(item.faces).normal' }
                elseif ($name -eq 'Mesh members' -and $key -eq 'normal') { '  normal: first(explode(item)).normal' }
                else { "  $($key): item.$key" }
             }) -join ",`n"
            $code=$code.Substring(0,$code.LastIndexOf("`n"))+"`nout {`n$body`n}"
            'Dot properties'; break
        }
        ' ' { 'Basics'; break }
        '^(explode|loft|sweep|planar|subdivide_uv|surface_at|normal_at|solid_extrude|cap|union|difference|intersection|mesh|set_vertex|triangulate|flip_mesh|box|sphere|cylinder|extrude)$' { 'Surfaces & solids'; break }
        '^(line|rec|circle|ellipse|arc|trim|point_at|polyline|divide|reverse_curve|bounds|bounds_all|offset|join_curves|split_curve|fillet|closest_point|intersections|divide_length)$' { 'Profiles'; break }
        '^(point|vector|plane|decompose_plane|local_point|rotate|move|unit|amplitude|dot|cross|angle|distance|project_vector|lerp|translation|scaling|transform|compose)$' { 'Frames & vectors'; break }
        '^(map_index|filter_index|map_branches|filter_branches|item_at|with_paths|simplify|repath|align_parent|match_parent|parent_branch|tree|graft|flatten|paths|branch|branches|shortest|longest|cycle|strict)$' { 'Trees & matching'; break }
        '^(map|filter|sort_by|len|at|take|chunk|reverse|sum|average|range|series|first|last|drop|distinct|indices|partition|mask|dispatch)$' { 'Lists'; break }
        '^(if|overload|type_of|is_type|all|any|text|number|upper|lower|contains|split|join|rgb)$' { 'Logic & text'; break }
        default { 'Math' }
    }
    Add-Panel $name $group $entry.Help $code
}
$runtime=[Slg.Script].Assembly.GetType('Slg.Runtime')
$globals=$runtime.GetField('globals',36).GetValue([Activator]::CreateInstance($runtime,@($lib)))
$allCode=($cards.code -replace '(?m)^//.*','') -join "`n"
foreach($key in $globals.Keys) {
    if ($key.StartsWith('.') -and $allCode -cnotmatch ([regex]::Escape($key)+'\b')) { throw "Missing property $key" }
    if ($key -cmatch '^[a-z_]+$' -and $globals[$key] -is [Delegate] -and $key -notin 'neg','not','and','or' -and $allCode -cnotmatch ('\b'+$key+'\s*\(')) { throw "Missing function $key" }
}
$json=ConvertTo-Json -InputObject $cards.ToArray() -Compress -Depth 5
$template=Get-Content "$PSScriptRoot/Gallery.html" -Raw
[IO.File]::WriteAllText("$root/index.html",$template.Replace('/*CARDS*/[]',$json.Replace('<','\u003c')))
"Rendered $($cards.Count) panels, $(@($cards | Where-Object native).Count) compile only"
$editor.Dispose()
