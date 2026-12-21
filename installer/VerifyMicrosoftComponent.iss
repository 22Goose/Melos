{ Inno Setup 6 runs the installer as a 32-bit process, also in x64 install mode.
  WINTRUST_ACTION_GENERIC_VERIFY_V2 validates the file and Windows trust chain.
  Read the signer from that verified chain, not the file's version strings. }
type
  TTrustFile = record
    Size, Path, Handle, Subject: LongWord;
  end;
  TTrustData = record
    Size, Callback, Client, UI, Revocation, Choice, FileInfo, Action,
    State, Context, Flags, UIContext, Settings: LongWord;
  end;

function AllocTrustBuffer(Flags, Size: LongWord): LongWord;
  external 'LocalAlloc@kernel32.dll stdcall';
function FreeTrustBuffer(Memory: LongWord): LongWord;
  external 'LocalFree@kernel32.dll stdcall';
procedure CopyTrustPath(Dest: LongWord; Source: String; Size: LongWord);
  external 'RtlMoveMemory@kernel32.dll stdcall';
procedure CopyTrustInfo(Dest: LongWord; var Source: TTrustFile; Size: LongWord);
  external 'RtlMoveMemory@kernel32.dll stdcall';
procedure ReadCertContext(var Dest: LongWord; Source, Size: LongWord);
  external 'RtlMoveMemory@kernel32.dll stdcall';
function WinVerifyTrust(Window: LongWord; var Policy: TGUID; var Data: TTrustData): Integer;
  external 'WinVerifyTrust@wintrust.dll stdcall delayload';
function TrustProvider(State: LongWord): LongWord;
  external 'WTHelperProvDataFromStateData@wintrust.dll stdcall delayload';
function TrustSigner(Provider: LongWord; Index: LongWord; CounterSigner: Integer; CounterIndex: LongWord): LongWord;
  external 'WTHelperGetProvSignerFromChain@wintrust.dll stdcall delayload';
function TrustCertificate(Signer: LongWord; Index: LongWord): LongWord;
  external 'WTHelperGetProvCertFromChain@wintrust.dll stdcall delayload';
function TrustName(Cert, NameType, Flags, Param: LongWord; Name: String; Capacity: LongWord): LongWord;
  external 'CertGetNameStringW@crypt32.dll stdcall delayload';

function MicrosoftSigner(State: LongWord): Boolean;
var
  Provider, Signer, Cert, Context, Size: LongWord;
  Name: String;
begin
  Result := False;
  if State = 0 then Exit;
  Provider := TrustProvider(State);
  if Provider = 0 then Exit;
  Signer := TrustSigner(Provider, 0, 0, 0);
  if Signer = 0 then Exit;
  Cert := TrustCertificate(Signer, 0);
  if Cert = 0 then Exit;
  { CRYPT_PROVIDER_CERT starts with cbStruct followed by pCert. }
  ReadCertContext(Context, Cert + 4, 4);
  if Context = 0 then Exit;
  SetLength(Name, 256);
  Size := TrustName(Context, 4, 0, 0, Name, Length(Name));
  if (Size < 2) or (Size > 256) then Exit;
  SetLength(Name, Size - 1);
  Result := Name = 'Microsoft Corporation';
end;

function IsMicrosoftPrerequisite(const FileName: String): Boolean;
var
  Policy: TGUID;
  Info: TTrustFile;
  Data: TTrustData;
  Size: LongWord;
begin
  Result := False;
  if not FileExists(FileName) then Exit;
  try
    Policy := StringToGUID('{00AAC56B-CD44-11D0-8CC2-00C04FC295EE}');
    Info.Size := 16;
    Size := (Length(FileName) + 1) * 2;
    Info.Path := AllocTrustBuffer(64, Size);
    if Info.Path = 0 then Exit;
    try
      CopyTrustPath(Info.Path, FileName, Size);
      Data.Size := 52;
      Data.UI := 2; { WTD_UI_NONE }
      Data.Choice := 1; { WTD_CHOICE_FILE }
      Data.Action := 1; { WTD_STATEACTION_VERIFY }
      Data.Flags := $1000; { WTD_CACHE_ONLY_URL_RETRIEVAL }
      Data.FileInfo := AllocTrustBuffer(64, Info.Size);
      if Data.FileInfo = 0 then Exit;
      try
        CopyTrustInfo(Data.FileInfo, Info, Info.Size);
        try
          if WinVerifyTrust($FFFFFFFF, Policy, Data) = 0 then
            Result := MicrosoftSigner(Data.State);
        finally
          Data.Action := 2; { WTD_STATEACTION_CLOSE }
          WinVerifyTrust($FFFFFFFF, Policy, Data);
        end;
      finally
        FreeTrustBuffer(Data.FileInfo);
      end;
    finally
      FreeTrustBuffer(Info.Path);
    end;
  except
    Log('Cannot verify component: ' + GetExceptionMessage);
    Result := False;
  end;
end;

{ Hold the same file read-only from verification through launch. }
function OpenVerifiedComponent(const FileName: String): TFileStream;
begin
  Result := nil;
  try
    Result := TFileStream.Create(FileName, fmOpenRead or fmShareDenyWrite);
    if IsMicrosoftPrerequisite(FileName) then Exit;
    Log('Skipping unverified Microsoft component: ' + FileName);
  except
    Log('Skipping unavailable Microsoft component: ' + GetExceptionMessage);
  end;
  if Result <> nil then Result.Free;
  Result := nil;
end;
