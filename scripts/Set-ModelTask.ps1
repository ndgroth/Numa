[CmdletBinding(DefaultParameterSetName='Set')]
param(
    [Parameter(Mandatory,ParameterSetName='Set')][Parameter(Mandatory,ParameterSetName='Clear')]
    [ValidateSet('ActionSelection', 'Reasoning', 'Prose', 'Image', 'VoiceAnalysis', 'TextToSpeech', 'SoundEffects')][string]$Task,
    [Parameter(Mandatory,ParameterSetName='Set')][ValidateNotNullOrEmpty()][string]$Model,
    [Parameter(ParameterSetName='Set')][ValidateSet('none', 'minimal', 'low', 'medium', 'high', 'xhigh', 'default')][string]$ReasoningEffort,
    [Parameter(ParameterSetName='Set')][ValidateSet('auto', 'low', 'medium', 'high', 'xhigh', 'max', 'default')][string]$ImageQuality,
    [Parameter(ParameterSetName='Set')][Parameter(Mandatory,ParameterSetName='Clear')][switch]$Adult,
    [Parameter(Mandatory,ParameterSetName='Clear')][switch]$Clear,
    [Parameter(Mandatory,ParameterSetName='List')][switch]$List
)

$ErrorActionPreference = 'Stop'
if ($PSCmdlet.ParameterSetName -eq 'Clear' -and !($Adult -and $Clear)) { throw 'Use -Adult -Clear to clear an alternate.' }
if ($PSCmdlet.ParameterSetName -eq 'List' -and !$List) { throw 'Use -List to display model settings.' }
if ($Adult -and $Task -notin 'ActionSelection','Reasoning','Prose','Image','TextToSpeech','SoundEffects') {
    throw 'Adult settings apply only to ActionSelection, Reasoning, Prose, Image, TextToSpeech and SoundEffects.'
}
if (!$List -and !$Clear -and ($Model -ne $Model.Trim() -or $Model.Length -gt 200)) { throw 'Enter a model ID without surrounding whitespace.' }
if ($Task -in 'TextToSpeech','SoundEffects' -and ($PSBoundParameters.ContainsKey('ReasoningEffort') -or $PSBoundParameters.ContainsKey('ImageQuality'))) {
    throw "$Task accepts a model without reasoning effort or image quality."
}
if ($Task -eq 'Image' -and $PSBoundParameters.ContainsKey('ReasoningEffort')) { throw 'Use -ImageQuality for the image task.' }
if ($Task -ne 'Image' -and $PSBoundParameters.ContainsKey('ImageQuality')) { throw 'Use -ReasoningEffort for text tasks.' }

if (!$Clear -and $Task -eq 'SoundEffects' -and $Model -cne 'bytedance-seed/seed-audio-1-5') {
    if ($Model -cnotin 'eleven_text_to_sound_v2','eleven_text_to_sound_v3') { throw 'Select a supported ElevenLabs effects model or bytedance-seed/seed-audio-1-5.' }
} elseif (!$List -and !$Clear) {
    $catalogueUrl = switch ($Task) {
        'Image' { 'https://openrouter.ai/api/v1/images/models' }
        'TextToSpeech' { 'https://openrouter.ai/api/v1/audio/speech/models' }
        'SoundEffects' { 'https://openrouter.ai/api/v1/audio/speech/models' }
        default { 'https://openrouter.ai/api/v1/models' }
    }
    $catalogue = Invoke-RestMethod -Uri $catalogueUrl -TimeoutSec 30
    $selected = @($catalogue.data | Where-Object { $_.id -ceq $Model })
    if ($selected.Count -ne 1) { throw "Model '$Model' is not currently listed for this task type on OpenRouter." }
    if ($Adult -and $Task -eq 'Image') {
        $supported = $selected[0].supported_parameters
        if ('2:3' -notin $supported.aspect_ratio.values -or $supported.input_references.max -lt 1 -or
            ($supported.output_format.values -and 'png' -notin $supported.output_format.values)) {
            throw 'Choose an image model that supports portrait 2:3 output, PNG and a reference image.'
        }
    }
    if ($Task -eq 'SoundEffects') {
        $audio = $selected[0].output_modalities | Where-Object type -EQ 'speech' | Select-Object -First 1
        if ('mp3' -notin $audio.supported_parameters.response_format.values) {
            throw 'The selected sound model must support MP3 output.'
        }
    }
    elseif ($Task -eq 'TextToSpeech') {
        $speech = $selected[0].output_modalities | Where-Object type -EQ 'speech' | Select-Object -First 1
        $parameters = $speech.supported_parameters
        if (!$parameters.voice.values -or !($parameters.response_format.values | Where-Object { $_ -in 'mp3','wav' })) {
            throw 'Choose a speech model with named voices and MP3 or WAV output.'
        }
    }
    elseif ($Task -ne 'Image' -and 'response_format' -notin $selected[0].supported_parameters) {
        throw 'The selected model does not list the JSON response format required by the reader.'
    }
    if ($Task -ne 'Image' -and $PSBoundParameters.ContainsKey('ReasoningEffort') -and $ReasoningEffort -ne 'default' -and
        'reasoning' -notin $selected[0].supported_parameters -and 'reasoning_effort' -notin $selected[0].supported_parameters) {
        throw 'The selected model does not list a reasoning parameter.'
    }
    if ($Task -eq 'Image' -and $PSBoundParameters.ContainsKey('ImageQuality') -and $ImageQuality -ne 'default') {
        $qualities = @($selected[0].supported_parameters.quality.values)
        if ($ImageQuality -notin $qualities) { throw "The selected model does not list image quality '$ImageQuality'." }
    }
}

$changeEffort = $PSBoundParameters.ContainsKey('ReasoningEffort')
$changeQuality = $PSBoundParameters.ContainsKey('ImageQuality')
. (Join-Path $PSScriptRoot 'Start-Local.ps1')
$lock = Enter-NumaLock
try {
    Select-NumaPort -StopOnly
    if (!(Get-NumaPostmaster)) { throw 'Start the Numa database first.' }
    $connection = @('-X','-w','-qAt','-v','ON_ERROR_STOP=1','-h','127.0.0.1','-p',"$numaPort",'-U',$numaApp,'-d',$numaDb,'-f','-')
    $vars = @{
        PGPASSWORD = (Get-NumaPassword 'pg-app.txt')
        PGCONNECT_TIMEOUT = '4'
    }
    if ($List) {
        $listSql = @'
SELECT json_agg(json_build_object(
    'Task', task, 'Model', model, 'ReasoningEffort', reasoning_effort, 'ImageQuality', image_quality,
    'AdultModel', adult_model, 'AdultReasoningEffort', adult_reasoning_effort,
    'AdultImageQuality', adult_image_quality) ORDER BY task)
FROM numa_reader.model_task_settings;
'@
        $rows = Invoke-PgTool 'psql' $connection $vars $listSql
        ConvertFrom-Json -InputObject $rows
        return
    }
    $vars.NUMA_MODEL_TASK = $Task
    if ($Clear) {
        $clearSql = @'
\getenv model_task NUMA_MODEL_TASK
UPDATE numa_reader.model_task_settings
SET adult_model = NULL, adult_reasoning_effort = NULL, adult_image_quality = NULL
WHERE task = :'model_task'
RETURNING task;
'@
        $result = Invoke-PgTool 'psql' $connection $vars $clearSql
        if ($result -ne $Task) { throw 'The adult task setting was not cleared.' }
        Write-Output "Cleared the adult alternate for $Task."
        return
    }
    $vars.NUMA_MODEL_ID = $Model
    $vars.NUMA_MODEL_EFFORT = if ([string]::IsNullOrEmpty($ReasoningEffort) -or $ReasoningEffort -eq 'default') { '__default__' } else { $ReasoningEffort }
    $vars.NUMA_MODEL_QUALITY = if ([string]::IsNullOrEmpty($ImageQuality) -or $ImageQuality -eq 'default') { '__default__' } else { $ImageQuality }
    $vars.NUMA_MODEL_CHANGE_EFFORT = if ($changeEffort) { 'true' } else { 'false' }
    $vars.NUMA_MODEL_CHANGE_QUALITY = if ($changeQuality) { 'true' } else { 'false' }
    $readSql = if ($Adult) {
@'
\getenv model_task NUMA_MODEL_TASK
SELECT COALESCE(adult_reasoning_effort, '__default__') || '|' || COALESCE(adult_image_quality, '__default__')
FROM numa_reader.model_task_settings WHERE task = :'model_task';
'@
    } else {
@'
\getenv model_task NUMA_MODEL_TASK
SELECT COALESCE(reasoning_effort, '__default__') || '|' || COALESCE(image_quality, '__default__')
FROM numa_reader.model_task_settings WHERE task = :'model_task';
'@
    }
    $current = Invoke-PgTool 'psql' $connection $vars $readSql
    $parts = @($current -split '\|')
    if ($parts.Count -ne 2) { throw 'The task setting was not found.' }
    $effectiveEffort = if ($changeEffort) { $vars.NUMA_MODEL_EFFORT } else { $parts[0] }
    $effectiveQuality = if ($changeQuality) { $vars.NUMA_MODEL_QUALITY } else { $parts[1] }
    if ($Task -notin 'Image','SoundEffects','TextToSpeech' -and $effectiveEffort -ne '__default__' -and
        'reasoning' -notin $selected[0].supported_parameters -and 'reasoning_effort' -notin $selected[0].supported_parameters) {
        throw 'The existing reasoning level is incompatible. Select a compatible model or use -ReasoningEffort default.'
    }
    if ($Task -eq 'Image' -and $effectiveQuality -ne '__default__' -and
        $effectiveQuality -notin @($selected[0].supported_parameters.quality.values)) {
        throw 'The existing image quality is incompatible. Select a supported quality or use -ImageQuality default.'
    }
    $sql = if ($Adult) {
@'
\getenv model_task NUMA_MODEL_TASK
\getenv model_id NUMA_MODEL_ID
\getenv model_effort NUMA_MODEL_EFFORT
\getenv model_quality NUMA_MODEL_QUALITY
\getenv change_effort NUMA_MODEL_CHANGE_EFFORT
\getenv change_quality NUMA_MODEL_CHANGE_QUALITY
UPDATE numa_reader.model_task_settings
SET adult_model = :'model_id',
    adult_reasoning_effort = CASE WHEN :'change_effort'::boolean THEN NULLIF(:'model_effort', '__default__') ELSE adult_reasoning_effort END,
    adult_image_quality = CASE WHEN :'change_quality'::boolean THEN NULLIF(:'model_quality', '__default__') ELSE adult_image_quality END
WHERE task = :'model_task'
RETURNING task;
'@
    } else {
@'
\getenv model_task NUMA_MODEL_TASK
\getenv model_id NUMA_MODEL_ID
\getenv model_effort NUMA_MODEL_EFFORT
\getenv model_quality NUMA_MODEL_QUALITY
\getenv change_effort NUMA_MODEL_CHANGE_EFFORT
\getenv change_quality NUMA_MODEL_CHANGE_QUALITY
UPDATE numa_reader.model_task_settings
SET model = :'model_id',
    reasoning_effort = CASE WHEN :'change_effort'::boolean THEN NULLIF(:'model_effort', '__default__') ELSE reasoning_effort END,
    image_quality = CASE WHEN :'change_quality'::boolean THEN NULLIF(:'model_quality', '__default__') ELSE image_quality END
WHERE task = :'model_task'
RETURNING task;
'@
    }
    $result = Invoke-PgTool 'psql' $connection $vars $sql
    if ($result -ne $Task) { throw 'The task setting was not updated.' }
    if ($Adult) { Write-Output "Updated the adult alternate for $Task to $Model." }
    else { Write-Output "Updated $Task to $Model." }
} finally { $lock.Dispose() }
