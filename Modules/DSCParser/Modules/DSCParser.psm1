# DSCParser.CSharp PowerShell Module
# Loads the C# assembly using Assembly Load Context for isolation

$Script:ModuleRoot = $PSScriptRoot

# Check if running in PowerShell Core or Windows PowerShell
$Script:IsPowerShellCore = $PSVersionTable.PSEdition -eq 'Core'
$Script:AssemblyPath = Join-Path $Script:ModuleRoot "bin\DSCParser.CSharp.dll"
$Script:AssemblyLoaded = $false
$Script:DscResourceCache = $null
$Script:DscResourceCacheIsExplicit = $false
$Script:DiscoveredModules = [System.Collections.Generic.HashSet[System.String]]::new([System.StringComparer]::OrdinalIgnoreCase)
$Script:SchemaCaches = @{}

# Function to load the C# assembly using Assembly Load Context
function Initialize-DscParserAssembly
{
    [CmdletBinding()]
    [OutputType([System.Boolean])]
    param()

    if ($Script:AssemblyLoaded)
    {
        Write-Verbose "DSCParser.CSharp assembly is already initialized."
        return $true
    }

    try
    {
        # Check if assembly file exists
        if (-not (Test-Path -Path $Script:AssemblyPath))
        {
            throw "DSCParser.CSharp assembly not found at: $Script:AssemblyPath. Please build the C# project first."
        }

        Add-Type -Path $Script:AssemblyPath -ErrorAction Stop

        Write-Verbose -Message "Successfully loaded DSCParser.CSharp assembly (PowerShell $($PSVersionTable.PSEdition))"
        return $true
    }
    catch
    {
        Write-Error "Failed to load DSCParser.CSharp assembly: $_"
        return $false
    }
}

# Initialize the assembly on module import
$Script:AssemblyLoaded = Initialize-DscParserAssembly

<#
.SYNOPSIS
    Reads the resource keywords of a schema cache file.

.DESCRIPTION
    Reads each file once per session. Returns the module name and the keyword set of the cache, or
    nothing when the file is missing, has a different format or does not match the module files next to it.

.PARAMETER Path
    The path to the schema cache file in the folder of the module it describes.
#>
function Get-DscSchemaCacheKeyword
{
    [CmdletBinding()]
    [OutputType([System.Collections.Hashtable])]
    param
    (
        [Parameter(Mandatory = $true)]
        [System.String]
        $Path
    )

    $file = [System.IO.FileInfo]::new($Path)
    if (-not $file.Exists)
    {
        Write-Verbose -Message "The schema cache '$Path' does not exist."
        return
    }

    $cacheKey = "$($file.FullName)|$($file.Length)|$($file.LastWriteTimeUtc.Ticks)"
    if (-not $Script:SchemaCaches.ContainsKey($cacheKey))
    {
        $Script:SchemaCaches[$cacheKey] = $null

        # Line 1 is the header with the line number of every keyword, line 2 lists the source files
        $lines = [System.IO.File]::ReadAllLines($file.FullName)
        $header = ConvertFrom-Json -InputObject $lines[0]
        if ($header.formatVersion -ne 2)
        {
            Write-Verbose -Message "The schema cache '$Path' has the unsupported format version '$($header.formatVersion)'."
            return
        }

        $sources = ConvertFrom-Json -InputObject $lines[1]
        foreach ($source in $sources.PSObject.Properties)
        {
            $sourceFile = [System.IO.FileInfo]::new((Join-Path -Path $file.DirectoryName -ChildPath $source.Name.Replace('\', '/')))
            if (-not $sourceFile.Exists -or $sourceFile.Length -ne $source.Value.length)
            {
                Write-Verbose -Message "The schema cache '$Path' does not match the file '$($source.Name)'."
                return
            }
        }

        $keywordEntries = @()
        foreach ($keyword in $header.index.PSObject.Properties)
        {
            $keywordEntries += ConvertFrom-Json -InputObject $lines[$keyword.Value]
        }

        $Script:SchemaCaches[$cacheKey] = @{
            ModuleName = $header.module.name
            Keywords   = [DSCParser.PSDSC.DscKeywordSet]::FromSchemaCache($keywordEntries)
        }
    }

    return $Script:SchemaCaches[$cacheKey]
}

<#
.SYNOPSIS
    Converts a DSC configuration file or content to DSC objects.

.DESCRIPTION
    This function parses a DSC configuration file or string content and converts it
    into an array of hashtables representing each DSC resource instance.
    Uses the C# implementation with Assembly Load Context isolation.

.PARAMETER Path
    The path to the DSC configuration file to parse.

.PARAMETER Content
    The DSC configuration content as a string.

.PARAMETER IncludeComments
    Include comment metadata in the parsed output.

.PARAMETER Schema
    Optional schema definition for parsing.

.PARAMETER IncludeCIMInstanceInfo
    Include CIM instance information in the output. Default is $true.

.PARAMETER DscResources
    An array of DscResourceInfo objects to assist in parsing.

.PARAMETER SchemaCachePath
    The path to the DscSchemaCache.json file of a module. When the configuration only imports that module
    and the file is up to date, the resources are read from the file. DscResourceInfo and the analysis of
    the module are only used when the file cannot be used.

.EXAMPLE
    ConvertTo-DSCObject -Path "C:\DSCConfigs\MyConfig.ps1"

.EXAMPLE
    $content = Get-Content "MyConfig.ps1" -Raw
    ConvertTo-DSCObject -Content $content -IncludeComments $true
#>
function ConvertTo-DSCObject
{
    [CmdletBinding(DefaultParameterSetName = 'Path')]
    [OutputType([Array])]
    param
    (
        [Parameter(Mandatory = $true, ParameterSetName = 'Path')]
        [ValidateScript({
            if (-not ($_ | Test-Path)) {
                throw "File or folder does not exist"
            }
            if (-not ($_ | Test-Path -PathType Leaf)) {
                throw "The Path argument must be a file. Folder paths are not allowed."
            }
            return $true
        })]
        [System.String]
        $Path,

        [Parameter(Mandatory = $true, ParameterSetName = 'Content')]
        [System.String]
        $Content,

        [Parameter(ParameterSetName = 'Path')]
        [Parameter(ParameterSetName = 'Content')]
        [System.Boolean]
        $IncludeComments = $false,

        [Parameter(ParameterSetName = 'Path')]
        [Parameter(ParameterSetName = 'Content')]
        [System.String]
        $Schema,

        [Parameter(ParameterSetName = 'Path')]
        [Parameter(ParameterSetName = 'Content')]
        [System.Boolean]
        $IncludeCIMInstanceInfo = $true,

        [Parameter(ParameterSetName = 'Path')]
        [Parameter(ParameterSetName = 'Content')]
        [System.Object[]]
        $DscResourceInfo,

        [Parameter(ParameterSetName = 'Path')]
        [Parameter(ParameterSetName = 'Content')]
        [System.String]
        $SchemaCachePath
    )

    if (-not $Script:AssemblyLoaded)
    {
        throw "DSCParser.CSharp assembly is not loaded. Module initialization failed."
    }

    # Fully qualify path
    if ($PSCmdlet.ParameterSetName -eq 'Path')
    {
        $Path = (Resolve-Path -Path $Path).Path
    }

    try
    {
        $text = $Content
        if ($PSCmdlet.ParameterSetName -eq 'Path')
        {
            $text = [System.IO.File]::ReadAllText($Path)
        }

        $keywordSet = $null
        if (-not [System.String]::IsNullOrEmpty($SchemaCachePath))
        {
            $schemaCache = $null
            try
            {
                $schemaCache = Get-DscSchemaCacheKeyword -Path $SchemaCachePath
            }
            catch
            {
                Write-Warning -Message "The schema cache '$SchemaCachePath' could not be read: $($_.Exception.Message)"
            }

            if ($null -ne $schemaCache)
            {
                $moduleNames = [DSCParser.CSharp.DscParser]::GetReferencedModuleNames($text)
                if ($moduleNames.Count -eq 1 -and $moduleNames[0] -eq $schemaCache.ModuleName)
                {
                    $keywordSet = $schemaCache.Keywords
                }
            }
        }

        $resourceInfo = $null
        if ($null -ne $keywordSet)
        {
            Write-Verbose -Message "Using the schema cache '$SchemaCachePath'."
        }
        elseif ($PSBoundParameters.ContainsKey('DscResourceInfo'))
        {
            $Script:DscResourceCache = $DscResourceInfo
            $Script:DscResourceCacheIsExplicit = $true
        }
        elseif ($null -eq $Script:DscResourceCache -or -not $Script:DscResourceCacheIsExplicit)
        {
            if ($null -eq $Script:DscResourceCache)
            {
                $Script:DiscoveredModules.Clear()
            }
            $Script:DscResourceCacheIsExplicit = $false

            $referencedModules = [DSCParser.CSharp.DscParser]::GetReferencedModuleNames($text)

            if ($referencedModules.Count -eq 0)
            {
                if ($null -eq $Script:DscResourceCache)
                {
                    $Script:DscResourceCache = @(Get-DscResourceV2)
                }
            }
            else
            {
                foreach ($moduleName in $referencedModules)
                {
                    if (-not $Script:DiscoveredModules.Add($moduleName))
                    {
                        continue
                    }

                    $discoveredResources = @(Get-DscResourceV2 -Module $moduleName)
                    if ($null -ne $Script:DscResourceCache)
                    {
                        $discoveredResources = @($Script:DscResourceCache) + $discoveredResources
                    }

                    if ($discoveredResources.Count -gt 0)
                    {
                        $Script:DscResourceCache = $discoveredResources
                    }
                }
            }
        }

        $options = [DSCParser.CSharp.DscParseOptions]::new()
        if ($null -ne $keywordSet)
        {
            $options.Keywords = $keywordSet
        }
        else
        {
            $resourceInfo = $Script:DscResourceCache
        }

        # Set options
        $options.IncludeComments = $IncludeComments
        $options.IncludeCIMInstanceInfo = $IncludeCIMInstanceInfo
        if (-not [string]::IsNullOrEmpty($Schema))
        {
            $options.Schema = $Schema
        }

        # Buffer diagnostics and emit them after the call, so Write-Warning runs on the pipeline
        # thread and honours the caller's $WarningPreference. The sinks are process-wide statics.
        $parserWarnings = [System.Collections.Generic.List[System.String]]::new()
        $warningSink = [System.Action[System.String]] { param($Message) $parserWarnings.Add($Message) }
        [DSCParser.CSharp.DscParser]::WarningSink = $warningSink
        [DSCParser.PSDSC.DscResourceService]::WarningSink = $warningSink

        try
        {
            # Call ConvertToDscObject
            if ($PSCmdlet.ParameterSetName -eq 'Path')
            {
                $result = [DSCParser.CSharp.DscParser]::ConvertToDscObject($Path, $null, $options, $resourceInfo)
            }
            else
            {
                $result = [DSCParser.CSharp.DscParser]::ConvertToDscObject($null, $Content, $options, $resourceInfo)
            }
        }
        finally
        {
            [DSCParser.CSharp.DscParser]::WarningSink = $null
            [DSCParser.PSDSC.DscResourceService]::WarningSink = $null
            foreach ($parserWarning in $parserWarnings)
            {
                Write-Warning -Message $parserWarning
            }
        }

        # Convert result to array of hashtables
        $output = [System.Collections.Generic.List[System.Collections.Hashtable]]::new($result.Count)
        foreach ($item in $result)
        {
            $output.Add($item.ToHashtable())
        }

        return $output.ToArray()
    }
    catch
    {
        Write-Error "Error parsing DSC configuration: $_"
        throw
    }
}

<#
.SYNOPSIS
    Converts DSC objects back to DSC configuration text.

.DESCRIPTION
    This function takes an array of hashtables representing DSC resources
    and converts them back into DSC configuration text format.
    Uses the C# implementation with Assembly Load Context isolation.

.PARAMETER DSCResources
    An array of hashtables representing DSC resource instances.

.PARAMETER ChildLevel
    The indentation level for nested resources. Default is 0.

.EXAMPLE
    $resources = ConvertTo-DSCObject -Path "MyConfig.ps1"
    $dscText = ConvertFrom-DSCObject -DSCResources $resources
#>
function ConvertFrom-DSCObject
{
    [CmdletBinding()]
    [OutputType([System.String])]
    param(
        [Parameter(Mandatory = $true, ValueFromPipeline = $true)]
        [System.Collections.Hashtable[]]
        $DSCResources,

        [Parameter(Mandatory = $false)]
        [System.Int32]
        $ChildLevel = 0
    )

    begin
    {
        $result = [System.Collections.Generic.List[System.String]]::new($DSCResources.Count)
    }
    process
    {
        if (-not $Script:AssemblyLoaded)
        {
            throw "DSCParser.CSharp assembly is not loaded. Module initialization failed."
        }

        try
        {
            $result.Add([DSCParser.CSharp.DscParser]::ConvertFromDscObject($DSCResources, $ChildLevel))
        }
        catch
        {
            Write-Error "Error converting DSC objects: $_"
            throw
        }
    }
    end
    {
        return [System.String]::Join("", $result)
    }
}
