function Read-ReleaseSymbols {
    param([Parameter(Mandatory)][string] $Path)

    $name = [IO.Path]::GetFileNameWithoutExtension($Path)
    $main = $name -eq 'ActorMorpher'
    $utf8 = [Text.UTF8Encoding]::new($false, $true)

    function Test-VirtualPath([string] $Value) {
        return $Value -match '^/_/.+' -and $Value -notmatch '(^|/)\.\.(/|$)|:|//'
    }

    function Read-PortableSymbols($Reader) {
        $documents = foreach ($handle in $Reader.Documents) {
            $document = $Reader.GetString($Reader.GetDocument($handle).Name)
            Assert-PublicBytes -Data $utf8.GetBytes($document)
            $normalized = $document.Replace('\', '/')
            if ($main -and !(Test-VirtualPath $normalized)) { throw 'Invalid document path.' }
            $normalized
        }

        $prefixes = [Collections.Generic.List[string]]::new()
        foreach ($handle in $Reader.CustomDebugInformation) {
            $info = $Reader.GetCustomDebugInformation($handle)
            $bytes = $Reader.GetBlobBytes($info.Value)
            if ($bytes.Length) { Assert-PublicBytes -Data $bytes }
            switch ($Reader.GetGuid($info.Kind).ToString()) {
                '0e8a571b-6926-466e-b4ad-8ab04611f5fe' { # EmbeddedSource
                    $length = [BitConverter]::ToInt32($bytes, 0)
                    if ($length -lt 0) { throw 'Invalid embedded source length.' }
                    if ($length -eq 0) { break } # Uncompressed bytes already scanned.
                    $inputStream = [IO.MemoryStream]::new($bytes, 4, $bytes.Length - 4)
                    $inflater = [IO.Compression.DeflateStream]::new($inputStream, [IO.Compression.CompressionMode]::Decompress)
                    $source = [IO.MemoryStream]::new()
                    try {
                        $inflater.CopyTo($source)
                        if ($source.Length -ne $length) { throw 'Incomplete embedded source.' }
                        Assert-PublicBytes -Data $source.ToArray()
                    } finally {
                        $inflater.Dispose()
                        $source.Dispose()
                        $inputStream.Dispose()
                    }
                }
                'cc110556-a091-4d38-9fec-25ab9a351a6a' { # SourceLink
                    $json = [Text.Json.JsonDocument]::Parse($utf8.GetString($bytes))
                    try {
                        foreach ($map in $json.RootElement.GetProperty('documents').EnumerateObject()) {
                            $url = $map.Value.GetString()
                            Assert-PublicBytes -Data $utf8.GetBytes($map.Name)
                            Assert-PublicBytes -Data $utf8.GetBytes($url)
                            if (!$main) { continue }
                            $key = $map.Name.Replace('\', '/')
                            if (!(Test-VirtualPath $key) -or $key -cnotmatch '^[^*]+/\*\z' -or
                                $url -cnotmatch '^https://raw\.githubusercontent\.com/miqote69/ActorMorpher/[0-9a-fA-F]{40}/\*\z') {
                                throw 'Invalid SourceLink mapping.'
                            }
                            $prefixes.Add($key.TrimEnd('*'))
                        }
                    } finally { $json.Dispose() }
                }
            }
        }
        if ($main) {
            if (!$documents -or !$prefixes.Count) { throw 'Missing documents or SourceLink.' }
            foreach ($document in $documents) {
                if (!$prefixes.Exists({ param($prefix) $document.StartsWith($prefix, [StringComparison]::Ordinal) })) {
                    throw 'Unmapped document.'
                }
            }
        }
    }

    $stream = $null
    try {
        $stream = [IO.File]::OpenRead($Path)
        if ([IO.Path]::GetExtension($Path) -eq '.pdb') {
            $provider = [Reflection.Metadata.MetadataReaderProvider]::FromPortablePdbStream($stream)
            try { Read-PortableSymbols $provider.GetMetadataReader() } finally { $provider.Dispose() }
            return
        }
        $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $embedded = $false
            foreach ($entry in $pe.ReadDebugDirectory()) {
                if ($entry.Type -eq 'EmbeddedPortablePdb') {
                    $provider = $pe.ReadEmbeddedPortablePdbDebugDirectoryData($entry)
                    try { Read-PortableSymbols $provider.GetMetadataReader() } finally { $provider.Dispose() }
                    $embedded = $true
                } elseif ($entry.Type -eq 'CodeView') {
                    $codeView = $pe.ReadCodeViewDebugDirectoryData($entry).Path
                    $bytes = $utf8.GetBytes($codeView)
                    $normalized = $codeView.Replace('\', '/')
                    if ($main -or (Test-VirtualPath $normalized)) { Assert-PublicBytes -Data $bytes }
                    if (Test-VirtualPath $normalized) { continue }
                    if ($main -and $normalized -notmatch '^/|:|(^|/)\.\.(/|$)' -and $normalized -match '\.pdb\z') { continue }
                    # Only these upstream binaries carry absolute Linux CI paths.
                    $known = @{
                        'CSVFile' = 'F5C8CEB916EA47A3FEB9E6DC2E27882D03FCECC86F4D837FCA520B8BB5B7DC91'
                        'LuminaSupplemental.Excel' = 'C296A5349E5ECD2AF9DE87A372D8190A34EDFE241BEE6296CAB38326E784E79E'
                    }
                    if ($known[$name] -cne [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))) {
                        throw 'Unexpected CodeView path.'
                    }
                }
            }
            if ($main -and !$embedded) { throw 'Missing embedded PDB.' }
        } finally { $pe.Dispose() }
    } catch {
        throw 'Release symbol verification failed.'
    } finally { if ($stream) { $stream.Dispose() } }
}
