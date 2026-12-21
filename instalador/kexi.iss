; Instalador de Kexi (Inno Setup 6). Se arma con construir.ps1
#define Version GetStringFileInfo("salida\app\Kexi.exe", "ProductVersion")

[Setup]
AppId={{6E1D7C52-3B7A-4F0E-9C55-2A7B8E4D91F3}
AppName=Kexi
AppVersion={#Version}
AppVerName=Kexi {#Version}
AppPublisher=Kexi
VersionInfoVersion={#Version}
DefaultDirName={autopf}\Kexi
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=admin
MinVersion=6.1sp1
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Kexi_Instancia_Unica
OutputDir=salida
OutputBaseFilename=Kexi-Instalador-{#Version}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\Kexi.exe

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "escritorio"; Description: "Crear un acceso directo en el escritorio"

[Files]
Source: "salida\app\*"; DestDir: "{app}"; Excludes: "*.pdb,*.xml"; Flags: ignoreversion recursesubdirs
; Los usuarios de la base viven en security3.fdb: nunca se pisa al actualizar
Source: "cache\firebird\security3.fdb"; DestDir: "{app}\Firebird"; Flags: onlyifdoesntexist; Check: EsCaja
Source: "cache\firebird\*"; DestDir: "{app}\Firebird"; Excludes: "security3.fdb,firebird.conf,databases.conf,\doc,\examples,\help,\include,\lib,\misc,\system32,\udf,\plugins\udr,gpre.exe,qli.exe,*.bat"; Flags: ignoreversion recursesubdirs; Check: EsCaja

[Icons]
Name: "{autoprograms}\Kexi"; Filename: "{app}\Kexi.exe"
Name: "{autodesktop}\Kexi"; Filename: "{app}\Kexi.exe"; Tasks: escritorio

[Run]
Filename: "{app}\Kexi.exe"; Description: "Abrir Kexi"; Flags: nowait postinstall skipifsilent; Check: Preparado

[UninstallRun]
Filename: "{app}\Kexi.exe"; Parameters: "/quitar-servicio /silencioso"; RunOnceId: "QuitarServicio"; Flags: runhidden waituntilterminated

[UninstallDelete]
Type: filesandordirs; Name: "{app}\Firebird"

[Code]
var
  Rol: TInputOptionWizardPage;
  Ok: Boolean;

function EsCaja: Boolean;
begin
  Result := Rol.SelectedValueIndex = 0;
end;

function Preparado: Boolean;
begin
  Result := Ok;
end;

{ Kexi necesita .NET Framework 4.8. Windows 10 y 11 ya lo traen; en Windows 7 se instala sin internet
  si su instalador (ndp48-...exe) esta en la misma carpeta que este. }
function InitializeSetup: Boolean;
var
  Busca: TFindRec;
  Codigo: Integer;
begin
  Result := IsDotNetInstalled(net48, 0);
  if Result then Exit;
  if FindFirst(ExpandConstant('{src}\ndp48*.exe'), Busca) then
  begin
    FindClose(Busca);
    SuppressibleMsgBox('Primero se instalará .NET Framework 4.8, que Kexi necesita. Puede tardar varios minutos.', mbInformation, MB_OK, IDOK);
    Exec(ExpandConstant('{src}\') + Busca.Name, '/passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, Codigo);
    Result := IsDotNetInstalled(net48, 0);
    if (Codigo = 3010) or (Codigo = 1641) then
    begin
      MsgBox('Reinicie el equipo y vuelva a abrir este instalador.', mbInformation, MB_OK);
      Result := False;
      Exit;
    end;
  end;
  if not Result then
    SuppressibleMsgBox('Falta .NET Framework 4.8.' + #13#10#13#10 +
      'Descárguelo desde la página de Microsoft (versión "offline installer"), cópielo en la misma carpeta que este instalador y ábralo de nuevo.' + #13#10#13#10 +
      'En Windows 7 instale antes las actualizaciones KB4490628 y KB4474419.', mbError, MB_OK, IDOK);
end;

procedure InitializeWizard;
var
  Etiqueta: TNewStaticText;
  Previo: String;
begin
  Rol := CreateInputOptionPage(wpWelcome, '¿Qué rol cumple este equipo?', 'Cada negocio tiene una sola Caja principal.',
    'Si es su único computador, elija Caja principal.', True, False);
  Rol.Add('Caja principal: aquí se guardan los datos');
  Rol.Add('Equipo secundario: se conecta por la red a la Caja principal');
  Previo := ExpandConstant('{param:rol|}');
  if Previo = '' then Previo := GetPreviousData('rol', 'caja');
  if Previo = 'secundario' then Rol.SelectedValueIndex := 1 else Rol.SelectedValueIndex := 0;

  Etiqueta := TNewStaticText.Create(WizardForm);
  Etiqueta.Parent := WizardForm;
  Etiqueta.Caption := 'v{#Version}';
  Etiqueta.Left := ScaleX(12);
  Etiqueta.Top := WizardForm.CancelButton.Top + ScaleY(5);
  Etiqueta.Anchors := [akLeft, akBottom];
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  if EsCaja then SetPreviousData(PreviousDataKey, 'rol', 'caja') else SetPreviousData(PreviousDataKey, 'rol', 'secundario');
end;

{ La base se detiene antes de copiar, para poder reemplazar sus archivos }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Codigo: Integer;
begin
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\FirebirdServerKexi') then
    Exec(ExpandConstant('{sys}\net.exe'), 'stop FirebirdServerKexi', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Codigo: Integer;
  Orden: String;
begin
  if CurStep <> ssPostInstall then Exit;
  WizardForm.StatusLabel.Caption := 'Preparando la base de datos...';
  if EsCaja then Orden := '/preparar-caja' else Orden := '/preparar-secundario';
  if WizardSilent then Orden := Orden + ' /silencioso';
  Ok := Exec(ExpandConstant('{app}\Kexi.exe'), Orden, ExpandConstant('{app}'), SW_SHOW, ewWaitUntilTerminated, Codigo) and (Codigo = 0);
end;

function GetCustomSetupExitCode: Integer;
begin
  if Ok then Result := 0 else Result := 10;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    SuppressibleMsgBox('Kexi se desinstaló. Sus datos y respaldos NO se borraron: siguen en ' + ExpandConstant('{commonappdata}\Kexi') +
      '.' + #13#10#13#10 + 'Si instala Kexi de nuevo, los volverá a usar.', mbInformation, MB_OK, IDOK);
end;
