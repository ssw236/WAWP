#define public Dependency_NoExampleSetup
#include ".\InnoDependencyInstaller\CodeDependencies.iss"

[Setup]
#define MyAppSetupName 'WAWP'
#define MyAppVersion '1.25.0'
#define MyAppPublisher 'WAWP'
#define MyAppCopyright 'Soneliem, PWall and the WAWP contributors'
#define MyAppURL 'https://github.com/ssw236/WAWP'

; WAWP used to be NOWT. Keeping NOWT's ID (Inno used the app name when none was given) makes this
; upgrade an existing NOWT install, in its folder and as one entry in Apps, instead of installing
; WAWP next to it.
AppId=NOWT
AppName={#MyAppSetupName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppSetupName} {#MyAppVersion}
AppCopyright={#MyAppCopyright}
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
OutputBaseFilename={#MyAppSetupName}
DefaultGroupName={#MyAppSetupName}
; Not NOWT's Start menu folder from before the rename.
UsePreviousGroup=no
DefaultDirName={autopf}\{#MyAppSetupName}
UninstallDisplayIcon={app}\WAWP.exe
; Has Windows show the new icon when an older version is replaced.
ChangesAssociations=yes
SetupIconFile=..\WAWP\Assets\logo.ico
SourceDir=inno
OutputDir=out
AllowNoIcons=yes
; Its own words follow Windows' language each time, without asking: the question is which
; language WAWP should be in, on a page of its own below.
ShowLanguageDialog=no
UsePreviousLanguage=no
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

; remove next line if you only deploy 32-bit binaries and dependencies
ArchitecturesInstallIn64BitMode=x64

; The installer's own words, in Windows' language where Inno Setup has it, else in English. Which
; translations come with Inno Setup depends on its version, so each is used only if it's there.
#if FileExists(AddBackslash(CompilerPath) + "Languages/Danish.isl")
  #define HasDanish
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/German.isl")
  #define HasGerman
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Spanish.isl")
  #define HasSpanish
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/French.isl")
  #define HasFrench
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Italian.isl")
  #define HasItalian
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Dutch.isl")
  #define HasDutch
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Portuguese.isl")
  #define HasPortuguese
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/BrazilianPortuguese.isl")
  #define HasBrazilianPortuguese
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Russian.isl")
  #define HasRussian
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Swedish.isl")
  #define HasSwedish
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Turkish.isl")
  #define HasTurkish
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Arabic.isl")
  #define HasArabic
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Japanese.isl")
  #define HasJapanese
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/Korean.isl")
  #define HasKorean
#endif
#if FileExists(AddBackslash(CompilerPath) + "Languages/ChineseSimplified.isl")
  #define HasChineseSimplified
#endif

[Languages]
Name: en; MessagesFile: "compiler:Default.isl"
#ifdef HasDanish
Name: da; MessagesFile: "compiler:Languages\Danish.isl"
#endif
#ifdef HasGerman
Name: de; MessagesFile: "compiler:Languages\German.isl"
#endif
#ifdef HasSpanish
Name: es; MessagesFile: "compiler:Languages\Spanish.isl"
#endif
#ifdef HasFrench
Name: fr; MessagesFile: "compiler:Languages\French.isl"
#endif
#ifdef HasItalian
Name: it; MessagesFile: "compiler:Languages\Italian.isl"
#endif
#ifdef HasDutch
Name: nl; MessagesFile: "compiler:Languages\Dutch.isl"
#endif
#ifdef HasPortuguese
Name: pt; MessagesFile: "compiler:Languages\Portuguese.isl"
#endif
#ifdef HasBrazilianPortuguese
Name: ptbr; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
#endif
#ifdef HasRussian
Name: ru; MessagesFile: "compiler:Languages\Russian.isl"
#endif
#ifdef HasSwedish
Name: sv; MessagesFile: "compiler:Languages\Swedish.isl"
#endif
#ifdef HasTurkish
Name: tr; MessagesFile: "compiler:Languages\Turkish.isl"
#endif
#ifdef HasArabic
Name: ar; MessagesFile: "compiler:Languages\Arabic.isl"
#endif
#ifdef HasJapanese
Name: ja; MessagesFile: "compiler:Languages\Japanese.isl"
#endif
#ifdef HasKorean
Name: ko; MessagesFile: "compiler:Languages\Korean.isl"
#endif
#ifdef HasChineseSimplified
Name: zh; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif

[CustomMessages]
en.LanguageTitle=Language
en.LanguageQuestion=Which language should WAWP be shown in?
en.LanguageLater=You can change it later in the settings.
#ifdef HasDanish
da.LanguageTitle=Sprog
da.LanguageQuestion=Hvilket sprog skal WAWP vises på?
da.LanguageLater=Du kan ændre det senere i indstillingerne.
#endif
#ifdef HasGerman
de.LanguageTitle=Sprache
de.LanguageQuestion=In welcher Sprache soll WAWP angezeigt werden?
de.LanguageLater=Du kannst sie später in den Einstellungen ändern.
#endif
#ifdef HasSpanish
es.LanguageTitle=Idioma
es.LanguageQuestion=¿En qué idioma quieres ver WAWP?
es.LanguageLater=Puedes cambiarlo más tarde en los ajustes.
#endif
#ifdef HasFrench
fr.LanguageTitle=Langue
fr.LanguageQuestion=Dans quelle langue afficher WAWP ?
fr.LanguageLater=Vous pourrez la changer plus tard dans les paramètres.
#endif
#ifdef HasItalian
it.LanguageTitle=Lingua
it.LanguageQuestion=In quale lingua vuoi vedere WAWP?
it.LanguageLater=Puoi cambiarla in seguito nelle impostazioni.
#endif
#ifdef HasDutch
nl.LanguageTitle=Taal
nl.LanguageQuestion=In welke taal wil je WAWP zien?
nl.LanguageLater=Je kunt dit later wijzigen in de instellingen.
#endif
#ifdef HasPortuguese
pt.LanguageTitle=Idioma
pt.LanguageQuestion=Em que idioma quer ver o WAWP?
pt.LanguageLater=Pode mudá-lo mais tarde nas definições.
#endif
#ifdef HasBrazilianPortuguese
ptbr.LanguageTitle=Idioma
ptbr.LanguageQuestion=Em que idioma você quer ver o WAWP?
ptbr.LanguageLater=Você pode mudar isso depois nas configurações.
#endif
#ifdef HasRussian
ru.LanguageTitle=Язык
ru.LanguageQuestion=На каком языке показывать WAWP?
ru.LanguageLater=Его можно изменить позже в настройках.
#endif
#ifdef HasSwedish
sv.LanguageTitle=Språk
sv.LanguageQuestion=Vilket språk ska WAWP visas på?
sv.LanguageLater=Du kan ändra det senare i inställningarna.
#endif
#ifdef HasTurkish
tr.LanguageTitle=Dil
tr.LanguageQuestion=WAWP hangi dilde görünsün?
tr.LanguageLater=Bunu daha sonra ayarlardan değiştirebilirsiniz.
#endif
#ifdef HasArabic
ar.LanguageTitle=اللغة
ar.LanguageQuestion=بأي لغة تريد عرض WAWP؟
ar.LanguageLater=يمكنك تغييرها لاحقًا من الإعدادات.
#endif
#ifdef HasJapanese
ja.LanguageTitle=言語
ja.LanguageQuestion=WAWP をどの言語で表示しますか？
ja.LanguageLater=後から設定で変更できます。
#endif
#ifdef HasKorean
ko.LanguageTitle=언어
ko.LanguageQuestion=WAWP를 어떤 언어로 표시할까요?
ko.LanguageLater=나중에 설정에서 변경할 수 있습니다.
#endif
#ifdef HasChineseSimplified
zh.LanguageTitle=语言
zh.LanguageQuestion=WAWP 使用哪种语言显示？
zh.LanguageLater=之后可以在设置中更改。
#endif

; The language picked for WAWP, which reads it as it starts (WAWP/Helpers/AppLanguage.cs). A silent
; update asks nothing, so it changes nothing.
[Registry]
Root: HKCU; Subkey: "Software\WAWP"; ValueType: string; ValueName: "Language"; ValueData: "{code:PickedLanguage}"; Flags: uninsdeletekey; Check: AsksLanguage

[Files]
;#ifdef UseDirectX
;Source: "dxwebsetup.exe"; Flags: dontcopy noencryption
;#endif

Source: "WAWP.exe"; DestDir: "{app}"; DestName: "WAWP.exe"; Check: Dependency_IsX64; Flags: ignoreversion

; What NOWT installed before the rename: its exe and its shortcuts.
[InstallDelete]
Type: files; Name: "{app}\NOWT.exe"
Type: filesandordirs; Name: "{userprograms}\NOWT"
Type: filesandordirs; Name: "{commonprograms}\NOWT"
Type: files; Name: "{userdesktop}\NOWT.lnk"
Type: files; Name: "{commondesktop}\NOWT.lnk"

[Icons]
Name: "{group}\{#MyAppSetupName}"; Filename: "{app}\WAWP.exe"
Name: "{group}\{cm:UninstallProgram,{#MyAppSetupName}}"; Filename: "{uninstallexe}"; IconFilename: "{app}\WAWP.exe"
Name: "{userdesktop}\{#MyAppSetupName}"; Filename: "{app}\WAWP.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Run]
Filename: "{app}\WAWP.exe"; Description: "{cm:LaunchProgram,{#MyAppSetupName}}"; Flags: nowait postinstall skipifsilent
; Run silently (as WAWP's own updater and older versions' update prompt do), there's no last page
; to tick "Launch WAWP" on, so WAWP is simply reopened.
Filename: "{app}\WAWP.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent

[Code]
function InitializeSetup: Boolean;
begin
  Dependency_AddDotNet100Desktop;
  Result := True;
end;

var
  LanguageList: TNewComboBox;
  LanguageCodes: TStringList;

{ The language Windows is shown in, as WAWP names it: the low 10 bits are the language, and the
  rest the country's variant, which tells Serbian from Croatian and Bosnian. }
function WindowsLanguage: String;
var
  Shown: Integer;
begin
  Shown := GetUILanguage;
  case Shown and $3FF of
    $01: Result := 'ar';
    $04: Result := 'zh';
    $06: Result := 'da';
    $07: Result := 'de';
    $0A: Result := 'es';
    $0C: Result := 'fr';
    $10: Result := 'it';
    $11: Result := 'ja';
    $12: Result := 'ko';
    $13: Result := 'nl';
    $16: Result := 'pt';
    $19: Result := 'ru';
    $1D: Result := 'sv';
    $1F: Result := 'tr';
    $29: Result := 'fa';
    $2A: Result := 'vi';
    $39: Result := 'hi';
    $8C: Result := 'fa'; { Dari, the Persian of Afghanistan }
    $1A:
      case Shown shr 10 of
        2, 3, 6, 7, 9, 10, 11, 12: Result := 'sr';
      else
        Result := 'en';
      end;
  else
    Result := 'en';
  end;
end;

procedure OfferLanguage(const Code, Name: String);
begin
  LanguageCodes.Add(Code);
  LanguageList.Items.Add(Name);
end;

{ Asks which language WAWP should be in. The one picked before is already selected, or on a new
  PC the one Windows is in. }
<event('InitializeWizard')>
procedure AskLanguage;
var
  Page: TWizardPage;
  Later: TNewStaticText;
  Current: String;
  Index: Integer;
begin
  LanguageCodes := TStringList.Create;
  Page := CreateCustomPage(wpWelcome, CustomMessage('LanguageTitle'), CustomMessage('LanguageQuestion'));

  LanguageList := TNewComboBox.Create(Page);
  LanguageList.Parent := Page.Surface;
  LanguageList.Style := csDropDownList;
  LanguageList.Width := Page.SurfaceWidth;
  LanguageList.DropDownCount := 19;

  Later := TNewStaticText.Create(Page);
  Later.Parent := Page.Surface;
  Later.Top := LanguageList.Top + LanguageList.Height + ScaleY(10);
  Later.Caption := CustomMessage('LanguageLater');

  OfferLanguage('da', 'Dansk');
  OfferLanguage('de', 'Deutsch');
  OfferLanguage('en', 'English');
  OfferLanguage('es', 'Español');
  OfferLanguage('fr', 'Français');
  OfferLanguage('it', 'Italiano');
  OfferLanguage('nl', 'Nederlands');
  OfferLanguage('pt', 'Português');
  OfferLanguage('sr', 'Srpski');
  OfferLanguage('sv', 'Svenska');
  OfferLanguage('vi', 'Tiếng Việt');
  OfferLanguage('tr', 'Türkçe');
  OfferLanguage('ru', 'Русский');
  OfferLanguage('ar', 'العربية');
  OfferLanguage('fa', 'فارسی');
  OfferLanguage('hi', 'हिन्दी');
  OfferLanguage('ja', '日本語');
  OfferLanguage('zh', '中文');
  OfferLanguage('ko', '한국어');

  if not RegQueryStringValue(HKCU, 'Software\WAWP', 'Language', Current) then
    Current := WindowsLanguage;
  Index := LanguageCodes.IndexOf(Current);
  if Index < 0 then
    Index := LanguageCodes.IndexOf('en');
  LanguageList.ItemIndex := Index;
end;

function PickedLanguage(Param: String): String;
begin
  Result := LanguageCodes[LanguageList.ItemIndex];
end;

function AsksLanguage: Boolean;
begin
  Result := not WizardSilent;
end;
