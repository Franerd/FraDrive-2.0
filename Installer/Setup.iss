#ifndef Version
#define Version "2.0.0.24"
#endif
[Setup]
AppId=FraDrive.Desktop.v2
AppName=FraDrive 2.0
AppVersion={#Version}
DefaultDirName={localappdata}\Programs\FraDrive2
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\current\FraDrive.exe
SetupIconFile=App10b\FraDrive.ico
OutputBaseFilename=FraDrive-{#Version}-Windows-x64
Compression=zip/1
SolidCompression=no
CloseApplications=no
RestartApplications=no
WizardStyle=modern
[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
[Files]
Source: "App10b\*"; Excludes: "*.gz"; DestDir: "{app}\current"; Flags: ignoreversion
Source: "FraDriveUpdate.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "version.txt"; DestDir: "{app}\current"; Flags: ignoreversion
Source: "App10b\*.gz"; DestDir: "{app}\current"; Flags: ignoreversion nocompression
[Icons]
Name: "{autoprograms}\FraDrive 2.0"; Filename: "{app}\current\FraDrive.exe"; WorkingDir: "{app}\current"
Name: "{userstartup}\FraDrive 2.0"; Filename: "{app}\current\FraDrive.exe"; Parameters: "--startup"; WorkingDir: "{app}\current"
[Run]
Filename: "{app}\current\FraDrive.exe"; WorkingDir: "{app}\current"; Description: "Abrir o FraDrive ao concluir"; Flags: postinstall nowait skipifsilent unchecked; BeforeInstall: UnlockDesktop
[Code]
const
  AppLock = 'Local\FraDrive.Desktop.v2';
var
  DesktopHandle: THandle;
  CleanProfile: Boolean;

function NewMutex(Attributes: Integer; InitialOwner: Boolean; Name: String): THandle;
  external 'CreateMutexW@kernel32.dll stdcall';
function CloseMutex(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

procedure UnlockDesktop;
begin
  if DesktopHandle <> 0 then begin
    CloseMutex(DesktopHandle);
    DesktopHandle := 0;
  end;
end;

function CurrentPid(): Cardinal;
  external 'GetCurrentProcessId@kernel32.dll stdcall';
function SessionForProcess(Pid: Cardinal; var Session: Cardinal): Boolean;
  external 'ProcessIdToSessionId@kernel32.dll stdcall';

function SetWindowAttribute(Wnd: HWND; Attribute: Cardinal; var Value: Integer; Size: Cardinal): Integer;
  external 'DwmSetWindowAttribute@dwmapi.dll stdcall delayload';

procedure CurPageChanged(Page: Integer);
var DisableAnimation: Integer;
begin
  if (Page = wpFinished) and not WizardSilent then begin
    DisableAnimation := 1;
    try
      Log('FraDrive: disable final transition result=' +
        IntToStr(SetWindowAttribute(WizardForm.Handle, 3, DisableAnimation, 4)));
    except
      Log('FraDrive: desktop transitions unavailable');
    end;
  end;
end;

procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);
begin
  if (MaxProgress > 0) and not WizardSilent then
    WizardForm.ProgressGauge.Position := Round(0.95 * WizardForm.ProgressGauge.Max * CurProgress / MaxProgress);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpFinished) and not WizardSilent then begin
    { Release the visible wizard before the optional launch and setup cleanup. }
    WizardForm.Hide;
    Log('FraDrive: final wizard hidden');
  end;
end;

function InitializeSetup(): Boolean;
var Session: Cardinal;
begin
  Result := SessionForProcess(CurrentPid(), Session) and (Session <> 0);
  if not Result then
    SuppressibleMsgBox('Entre no Windows e execute o instalador no seu perfil.', mbError, MB_OK, IDOK);
end;

function Available: Boolean;
begin
  if DesktopHandle = 0 then begin
    DesktopHandle := NewMutex(0, False, AppLock);
    if DLLGetLastError = 183 then UnlockDesktop;
  end;
  Result := DesktopHandle <> 0;
end;

function AskClean: Boolean;
var Dialog: TSetupForm; Choice: TNewCheckBox; Info: TNewStaticText; Next, Cancel: TNewButton;
begin
  Result := False;
  Dialog := CreateCustomForm(476,232,True,True);
  try
    Dialog.Caption := 'Desinstalar o FraDrive';
    Dialog.ClientWidth := ScaleX(476);
    Dialog.ClientHeight := ScaleY(232);
    Dialog.Position := poScreenCenter;
    Choice := TNewCheckBox.Create(Dialog);
    Choice.Parent := Dialog;
    Choice.SetBounds(ScaleX(20), ScaleY(16), ScaleX(436), ScaleY(26));
    Choice.Caption := 'Fazer desinstalação limpa';
    Choice.Checked := False;
    Choice.Font.Style := [fsBold];
    Info := TNewStaticText.Create(Dialog);
    Info.Parent := Dialog;
    Info.AutoSize := False;
    Info.WordWrap := True;
    Info.SetBounds(ScaleX(20), ScaleY(52), ScaleX(436), ScaleY(130));
    Info.Caption := 'Marque para excluir deste usuário do Windows as unidades configuradas, preferências, credenciais e sessões locais do FraDrive, além do cache sincronizado.' + #13#10#13#10 +
      'Os arquivos na nuvem, o WinFsp e o .NET serão mantidos.' + #13#10#13#10 +
      'Deixe desmarcada para manter os dados locais e reutilizar as configurações na próxima instalação.';
    Next := TNewButton.Create(Dialog);
    Next.Parent := Dialog;
    Next.Caption := 'Continuar';
    Next.SetBounds(ScaleX(244), ScaleY(188), ScaleX(100), ScaleY(28));
    Next.ModalResult := mrOk;
    Next.Default := True;
    Cancel := TNewButton.Create(Dialog);
    Cancel.Parent := Dialog;
    Cancel.Caption := 'Cancelar';
    Cancel.SetBounds(ScaleX(354), ScaleY(188), ScaleX(102), ScaleY(28));
    Cancel.ModalResult := mrCancel;
    Cancel.Cancel := True;
    Result := Dialog.ShowModal = mrOk;
    CleanProfile := Result and Choice.Checked;
  finally
    Dialog.Free;
  end;
end;

function SafeCache(Tool: String): Boolean;
var Code: Integer;
begin
  Result := Exec(Tool, '--check-cache', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function InitializeUninstall(): Boolean;
begin
  Result := Available and SafeCache(ExpandConstant('{app}\FraDriveUpdate.exe'));
  if not Result then
    SuppressibleMsgBox('Feche o FraDrive e confira os envios pendentes antes de desinstalar.', mbError, MB_OK, IDOK)
  else if not UninstallSilent then Result := AskClean;
end;

procedure RemoveLegacyStartup;
var V: String;
begin
  if RegQueryStringValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','FraDrive2',V) and
     (CompareText(V, ExpandConstant('"{app}\current\FraDrive.exe" --startup')) = 0) then
    RegDeleteValue(HKCU,'Software\Microsoft\Windows\CurrentVersion\Run','FraDrive2');
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Code: Integer;
begin
  if (Step = usUninstall) and CleanProfile then begin
    if not Exec(ExpandConstant('{app}\FraDriveUpdate.exe'), '--purge-local-profile', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
      MsgBox('Não foi possível concluir a limpeza. Confira os dados locais antes de reinstalar.', mbError, MB_OK);
  end;
  if Step = usPostUninstall then RemoveLegacyStartup;
end;

function Prerequisite(Name, Hash, Args: String; var Restart: Boolean): Boolean;
var Path, Exe: String; Code: Integer;
begin
  Result := False;
  Path := ExpandConstant('{src}\') + Name;
  if not FileExists(Path) or (CompareText(GetSHA256OfFile(Path),Hash) <> 0) then exit;
  Exe := Path;
  if Name = 'winfsp.msi' then begin
    Exe := ExpandConstant('{sys}\msiexec.exe');
    Args := '/i "' + Path + '" ' + Args;
  end;
  if not ShellExec('runas',Exe,Args,'',SW_SHOW,ewWaitUntilTerminated,Code) then exit;
  if Code=3010 then Restart:=True;
  Result := Code=0;
end;

function HasDesktop: Boolean;
var Find: TFindRec; Base: String;
begin
  Result := False;
  Base := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\');
  if FindFirst(Base+'10.0.*',Find) then begin
    try
      repeat
        if FileExists(Base+Find.Name+'\PresentationFramework.dll') then begin
          Result := True;
          break;
        end;
      until not FindNext(Find);
    finally
      FindClose(Find);
    end;
  end;
end;

function HasWinFsp: Boolean;
begin
  Result := FileExists(ExpandConstant('{commonpf32}\WinFsp\bin\winfsp-x64.dll'))
    and RegKeyExists(HKLM,'SYSTEM\CurrentControlSet\Services\WinFsp.Launcher');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Old: AnsiString; Path: String; Before, After: Int64;
begin
  Result := 'Feche o FraDrive antes de continuar.';
  if not Available then exit;
  Result := 'Verifique a instalação e a versão anterior.';
  Path := ExpandConstant('{app}\current\');
  if FileExists(Path+'.trial') then exit;
  if DirExists(Path) then begin
    if not LoadStringFromFile(Path+'version.txt',Old) then exit;
    if not StrToVersion(Trim(String(Old)),Before) or not StrToVersion('{#Version}',After) then exit;
    if ComparePackedVersion(Before,After)>0 then exit;
  end;
  ExtractTemporaryFile('FraDriveUpdate.exe');
  Result := 'Confira o cache e conclua os envios pendentes.';
  if not SafeCache(ExpandConstant('{tmp}\FraDriveUpdate.exe')) then exit;
  if not HasDesktop then begin
    Result := 'É necessário instalar o .NET Desktop Runtime 10 x64. Confira desktop.exe.';
    if not Prerequisite('desktop.exe','CB64D47D25E65B95D9A33ACACABC8742BF432DB2CC687E0642765566FC3A3FD3','/install /passive /norestart', NeedsRestart) then exit;
    if not HasDesktop then exit;
  end;
  if not HasWinFsp then begin
    Result := 'É necessário instalar o WinFsp. Confira winfsp.msi.';
    if not Prerequisite('winfsp.msi','36CE01F9EEDBBE6842B7FB4BEDC79D7D4F71983E8ACEB6877B46A07B331C7E19','/passive /norestart', NeedsRestart) then exit;
    if not HasWinFsp then exit;
  end;
  Result := '';
end;

procedure RemoveLegacyEngine(Name, Hash: String);
var P: String;
begin
  P := ExpandConstant('{app}\current\') + Name;
  if FileExists(P) and FileExists(P+'.gz') then begin
    if CompareText(GetSHA256OfFile(P),Hash)=0 then begin
      if not DeleteFile(P) then Log('Unable to remove old engine: '+Name);
    end;
  end;
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if Step = ssPostInstall then begin
    Log('FraDrive: finalizing installation');
    RemoveLegacyStartup;
    if not WizardSilent then begin
      WizardForm.StatusLabel.Caption := 'Finalizando a instalação do FraDrive…';
      WizardForm.StatusLabel.Update;
    end;
    RemoveLegacyEngine('rclone.exe','A85E45EA173C71FBA29698C784A2AF6173A3BAAFC522E67B409C3DE6C4AD80C7');
    RemoveLegacyEngine('fdnames.exe','AFEFCFB0490C773F6CEBA085A6D119DA392A4A48A33CFBE316D6530C526B76DF');
    RemoveLegacyEngine('tera.exe','8DC1CC2FFEFA66E9E15504784C9AEF91BC10A0C0438A513A821EA9C5C3D5BBDB');
    RemoveLegacyEngine('TeraMotor.exe','1734FBD5B7E2B8FFCB3B74D04A192B8859981DB7DEF1044186E27FB6BFF15169');
    if not WizardSilent then
      WizardForm.ProgressGauge.Position := WizardForm.ProgressGauge.Max;
    Log('FraDrive: installation complete');
  end;
end;
