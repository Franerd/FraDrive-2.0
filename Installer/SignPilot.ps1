param(
 [Parameter(Mandatory)][string]$Path,
 [Parameter(Mandatory)][string]$SignTool,
 [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{40}\z')][string]$Thumbprint,
 [Parameter(Mandatory)][uri]$TimestampUrl
)
$ErrorActionPreference='Stop'
if(!$TimestampUrl.IsAbsoluteUri -or $TimestampUrl.Scheme -ne 'https' -or $TimestampUrl.UserInfo){throw 'HTTPS timestamp URL required'}
if((Get-AuthenticodeSignature -LiteralPath $Path).Status -ne 'NotSigned'){throw 'Expected unsigned input'}
& $SignTool sign /sha1 $Thumbprint /fd SHA256 /tr $TimestampUrl.AbsoluteUri /td SHA256 $Path
if($LASTEXITCODE){throw 'Signing failed'}
& $SignTool verify /pa /all /tw $Path
if($LASTEXITCODE){throw 'Signature verification failed'}
$sig=Get-AuthenticodeSignature -LiteralPath $Path
if($sig.Status -ne 'Valid' -or !$sig.TimeStamperCertificate -or $sig.SignerCertificate.Thumbprint -ne $Thumbprint){throw 'Unexpected signer or timestamp'}
