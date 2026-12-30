// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
// Windows notification-area host. No data or file names from the network reach this process.
#define WIN32_LEAN_AND_MEAN
#define UNICODE
#define _UNICODE
#include <windows.h>
#include <shellapi.h>
#include <sddl.h>
#include <strsafe.h>
#include <string>

static std::wstring exe,dir;
static HWND hwnd;
static HANDLE opened,verify,child,link[8];
static DWORD pid;
static bool pending,linked,registered,visibleOnce;
static NOTIFYICONDATAW ni{};
static HICON offIcon,onIcon;
static int iconPixels;
static bool lightTray;
static UINT recreated;
static ULONGLONG started;
static int status,misses;
static unsigned failures;
static ULONGLONG launched;
constexpr auto health=L"Local\\ThorDesk.Check.2";
constexpr UINT notification=WM_APP+31;
constexpr auto entry=L"Local\\ThorDesk.Shell.2";
static void trace(const wchar_t* message,int code=0){
 wchar_t b[320]; SYSTEMTIME t; GetLocalTime(&t);
 StringCchPrintfW(b,320,L"%04d-%02d-%02d %02d:%02d:%02d.%03d pid=%lu +%llu ms %s %d\r\n",
 t.wYear,t.wMonth,t.wDay,t.wHour,t.wMinute,t.wSecond,t.wMilliseconds,
 GetCurrentProcessId(),GetTickCount64()-started,message,code);
 char bytes[960]; int n=WideCharToMultiByte(CP_UTF8,0,b,-1,bytes,sizeof bytes,nullptr,nullptr);
 auto path=dir+L"..\\state\\tray.log";
 HANDLE f=CreateFileW(path.c_str(),FILE_APPEND_DATA,FILE_SHARE_READ|FILE_SHARE_WRITE,nullptr,OPEN_ALWAYS,FILE_ATTRIBUTE_NORMAL,nullptr);
 if(f!=INVALID_HANDLE_VALUE){DWORD w;if(n>1&&GetFileSize(f,nullptr)<512000)WriteFile(f,bytes,n-1,&w,nullptr);CloseHandle(f);}
}
static bool admin(){
 BYTE b[SECURITY_MAX_SID_SIZE];DWORD n=sizeof b;BOOL member;
 return !CreateWellKnownSid(WinBuiltinAdministratorsSid,nullptr,b,&n)||!CheckTokenMembership(nullptr,b,&member)||member;
}
// The tray shares the caller's integrity level but never retains administrator group rights.
// The interactive panel and all network/file handling are always medium integrity.
static PROCESS_INFORMATION spawn(bool panel,bool startup=false){
 PROCESS_INFORMATION pi{};HANDLE original=nullptr,token=nullptr;
 BYTE group[SECURITY_MAX_SID_SIZE],medium[SECURITY_MAX_SID_SIZE];DWORD n=sizeof group;
 SID_AND_ATTRIBUTES drop{group,0};
 auto target=panel?dir+L"ThorPanel.exe":exe;
 std::wstring line=L"\""+target+L"\" "+(panel?L"--panel "+std::to_wstring(GetCurrentProcessId()):startup?L"--shell-login":L"--shell");
 if(!OpenProcessToken(GetCurrentProcess(),TOKEN_DUPLICATE|TOKEN_QUERY|TOKEN_ADJUST_DEFAULT|TOKEN_ASSIGN_PRIMARY,&original))return pi;
 do{
  if(!CreateWellKnownSid(WinBuiltinAdministratorsSid,nullptr,group,&n))break;
  if(panel){
    if(!DuplicateTokenEx(original,MAXIMUM_ALLOWED,nullptr,SecurityImpersonation,TokenPrimary,&token))break;
    n=sizeof medium;
    if(!CreateWellKnownSid(WinMediumLabelSid,nullptr,medium,&n))break;
    TOKEN_MANDATORY_LABEL level{{medium,SE_GROUP_INTEGRITY}};
    if(!SetTokenInformation(token,TokenIntegrityLevel,&level,sizeof level+n))break;
  }else if(!CreateRestrictedToken(original,DISABLE_MAX_PRIVILEGE,1,&drop,0,nullptr,0,nullptr,&token))break;
  alignas(void*) BYTE user[sizeof(TOKEN_USER)+SECURITY_MAX_SID_SIZE];
  if(!GetTokenInformation(original,TokenUser,user,sizeof user,&n))break;
  LPWSTR id=nullptr;
  if(!ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(user)->User.Sid,&id))break;
  auto dacl=std::wstring(L"D:(A;;GA;;;SY)(A;;GA;;;")+id+L")";LocalFree(id);
  PSECURITY_DESCRIPTOR sd=nullptr;
  if(!ConvertStringSecurityDescriptorToSecurityDescriptorW(dacl.c_str(),SDDL_REVISION_1,&sd,nullptr))break;
  TOKEN_DEFAULT_DACL def{};BOOL present,defaulted;
  bool good=GetSecurityDescriptorDacl(sd,&present,&def.DefaultDacl,&defaulted)&&present&&def.DefaultDacl&&
    SetTokenInformation(token,TokenDefaultDacl,&def,sizeof def);
  LocalFree(sd);if(!good)break;
  STARTUPINFOW si{};si.cb=sizeof si;
  if(CreateProcessAsUserW(token,target.c_str(),line.data(),nullptr,nullptr,FALSE,0,nullptr,dir.c_str(),&si,&pi))
   CloseHandle(pi.hThread);
 }while(false);
 DWORD error=GetLastError();CloseHandle(original);if(token)CloseHandle(token);SetLastError(error);return pi;
}
static bool rect(){
 NOTIFYICONIDENTIFIER key{sizeof key,hwnd,1,{}};RECT r{};
 return Shell_NotifyIconGetRect(&key,&r)==S_OK&&r.right>r.left&&r.bottom>r.top;
}
static void loadMarks(){
 DWORD value=0,n=sizeof(value);
 RegGetValueW(HKEY_CURRENT_USER,L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
   L"SystemUsesLightTheme",RRF_RT_REG_DWORD,nullptr,&value,&n);
 const bool light=value!=0;
 UINT dpi=GetDpiForWindow(FindWindowW(L"Shell_TrayWnd",nullptr));
 int px=GetSystemMetricsForDpi(SM_CXSMICON,dpi?dpi:96);
 if(px<16||px>256)px=16;
 if(offIcon&&onIcon&&lightTray==light&&iconPixels==px)return;
 auto load=[&](int id){return static_cast<HICON>(LoadImageW(GetModuleHandleW(nullptr),
      MAKEINTRESOURCEW(id),IMAGE_ICON,px,px,LR_DEFAULTCOLOR));};
 HICON off=load(light?103:101),on=load(light?104:102);
 if(!off||!on){
  if(off)DestroyIcon(off);
  if(on)DestroyIcon(on);
  trace(L"tray icon resource missing");return;
 }
 if(offIcon)DestroyIcon(offIcon);
 if(onIcon)DestroyIcon(onIcon);
 offIcon=off;onIcon=on;lightTray=light;iconPixels=px;
 trace(light?L"wave light px":L"wave dark px",px);
}
static void syncIcon(){
 static const wchar_t* tips[]={L"Thor 华为分享 · 接收已关闭",L"Thor 华为分享 · 正在连接",L"Thor 华为分享 · 等待重连",L"Thor 华为分享 · 接收已开启"};
 ni.hIcon=status==3?onIcon:offIcon;StringCchCopyW(ni.szTip,ARRAYSIZE(ni.szTip),tips[status]);
 if(registered&&Shell_NotifyIconW(NIM_MODIFY,&ni)){trace(L"tray state",status);return;}
 registered=Shell_NotifyIconW(NIM_ADD,&ni)!=FALSE;
 if(!registered)registered=Shell_NotifyIconW(NIM_MODIFY,&ni)!=FALSE;
 trace(registered?L"shell accepted":L"shell error",registered?0:GetLastError());
 SetTimer(hwnd,1,registered?100:2000,nullptr);
}
static void relay(bool check=false){
 if(linked){
  if(!check)AllowSetForegroundWindow(pid);
  SetEvent(link[check?5:0]);
 }else if(!check)pending=true;
}
static void releasePanel(){
 for(auto &h:link){if(h)CloseHandle(h);h=nullptr;}
 if(child)CloseHandle(child);child=nullptr;pid=0;linked=false;
}
static void retryPanel(){
 if(failures<6)++failures;
 SetTimer(hwnd,3,failures==6?60000:1000u<<failures,nullptr);
}
static void startPanel(){
 auto p=spawn(true);child=p.hProcess;pid=p.dwProcessId;
 SetEnvironmentVariableW(L"THOR_LIVE_UPDATE",nullptr);
 if(!child){trace(L"panel launch failed",GetLastError());retryPanel();return;}
 launched=GetTickCount64();
 trace(L"panel start",pid); SetTimer(hwnd,2,20,nullptr);
}
static void connect(){
 if(!child){KillTimer(hwnd,2);return;}
 if(GetTickCount64()-launched>3000)SetTimer(hwnd,2,1000,nullptr);
 // Medium-side events carry only button activations and the two status bits.
 for(int i=0;i<8;i++)if(!link[i]){
   auto name=L"Local\\ThorDesk.Link."+std::to_wstring(pid)+L"."+std::to_wstring(i);
   link[i]=OpenEventW(i==0||i==5?EVENT_MODIFY_STATE:SYNCHRONIZE,FALSE,name.c_str());
   if(!link[i])return;
 }
 KillTimer(hwnd,2);linked=true;trace(L"panel ready",pid);
 if(pending){pending=false;relay();}
}
static void checkIcon(){
 if(rect()){
  if(!visibleOnce)trace(L"icon rectangle verified");
  visibleOnce=true;misses=0;SetTimer(hwnd,1,60000,nullptr);
 }else{
  visibleOnce=false;
  if(++misses==2){Shell_NotifyIconW(NIM_DELETE,&ni);registered=false;syncIcon();}
  else if(misses>2){syncIcon();SetTimer(hwnd,1,15000,nullptr);}
  else SetTimer(hwnd,1,700,nullptr);
 }
}
static LRESULT CALLBACK window(HWND w,UINT msg,WPARAM wp,LPARAM lp){
 if(msg==recreated&&recreated){registered=visibleOnce=false;loadMarks();syncIcon();return 0;}
 if(ni.hWnd&&(msg==WM_SETTINGCHANGE||msg==WM_DISPLAYCHANGE||msg==WM_DPICHANGED||msg==WM_THEMECHANGED)){
  SetTimer(w,4,250,nullptr);
 }
 if(msg==notification&&wp==1){
  if(lp==WM_LBUTTONUP||lp==WM_RBUTTONUP||lp==NIN_KEYSELECT){relay();}
  return 0;
 }
 if(msg==WM_TIMER){
  if(wp==1)checkIcon();
  if(wp==2)connect();
  if(wp==3){KillTimer(w,3);if(!child)startPanel();}
  if(wp==4){KillTimer(w,4);loadMarks();syncIcon();}
  return 0;
 }
 if(msg==WM_ENDSESSION&&wp)PostQuitMessage(0);
 return DefWindowProcW(w,msg,wp,lp);
}
int WINAPI wWinMain(HINSTANCE mod,HINSTANCE,LPWSTR cmd,int){
 started=GetTickCount64();
 if(!wcscmp(cmd,L"--check")){
  HANDLE e=OpenEventW(EVENT_MODIFY_STATE,FALSE,health);
  if(!e)return 9;
  BOOL ok=SetEvent(e);CloseHandle(e);return ok?0:10;
 }
 const bool fromLogin=!wcscmp(cmd,L"--startup")||!wcscmp(cmd,L"--shell-login");
 const bool shell=!wcscmp(cmd,L"--shell")||!wcscmp(cmd,L"--shell-login");
 if(!shell){
   HANDLE other=OpenEventW(EVENT_MODIFY_STATE,FALSE,entry);
   if(other){if(!fromLogin)SetEvent(other);CloseHandle(other);return 0;}
 }
 wchar_t filename[MAX_PATH];DWORD len=GetModuleFileNameW(nullptr,filename,MAX_PATH);if(!len||len>=MAX_PATH)return 2;
 exe=filename;dir=exe.substr(0,exe.rfind(L'\\')+1);
 if(admin()){
   if(shell)return 3;
   auto p=spawn(false,fromLogin);if(!p.hProcess)return 1000+GetLastError();CloseHandle(p.hProcess);return 0;
 }
 opened=CreateEventW(nullptr,FALSE,FALSE,entry);if(!opened)return 5;
 if(GetLastError()==ERROR_ALREADY_EXISTS){if(!fromLogin)SetEvent(opened);CloseHandle(opened);return 0;}
 verify=CreateEventW(nullptr,FALSE,FALSE,health);if(!verify)return 8;
 SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
 recreated=RegisterWindowMessageW(L"TaskbarCreated");
 WNDCLASSW cls{};cls.hInstance=mod;cls.lpfnWndProc=window;cls.lpszClassName=L"ThorDesk.Notify.2";
 if(!RegisterClassW(&cls))return 6;
 hwnd=CreateWindowExW(WS_EX_TOOLWINDOW,cls.lpszClassName,L"",WS_POPUP,0,0,0,0,nullptr,nullptr,mod,nullptr);
 if(!hwnd)return 7;
 loadMarks();
 ni.cbSize=sizeof ni;ni.hWnd=hwnd;ni.uID=1;ni.uFlags=NIF_MESSAGE|NIF_ICON|NIF_TIP;ni.uCallbackMessage=notification;
 trace(L"tray admin",admin());syncIcon();startPanel();
 bool done=false;
 while(!done){
  HANDLE waits[]={opened,verify,child,link[1]};
  DWORD count=linked?4:(child?3:2);
  DWORD r=MsgWaitForMultipleObjectsEx(count,waits,INFINITE,QS_ALLINPUT,MWMO_INPUTAVAILABLE);
  if(r==WAIT_OBJECT_0){if(!registered)syncIcon();relay();}
  else if(r==WAIT_OBJECT_0+1){relay(true);}
  else if(child&&r==WAIT_OBJECT_0+2){
   DWORD exit=1;GetExitCodeProcess(child,&exit);
   bool clean=linked&&WaitForSingleObject(link[4],0)==WAIT_OBJECT_0;
   KillTimer(hwnd,2);releasePanel();trace(L"panel exited",exit);
   if(clean){done=true;continue;}
   if(GetTickCount64()-launched>60000)failures=0;
   status=0;syncIcon();retryPanel();
  }else if(r==WAIT_OBJECT_0+3&&linked){
    status=(WaitForSingleObject(link[2],0)==WAIT_OBJECT_0?1:0)+(WaitForSingleObject(link[3],0)==WAIT_OBJECT_0?2:0);
    syncIcon();
  }else if(r==WAIT_FAILED)break;
  MSG m;while(PeekMessageW(&m,nullptr,0,0,PM_REMOVE)){
    if(m.message==WM_QUIT){done=true;break;}
    TranslateMessage(&m);DispatchMessageW(&m);
  }
 }
 Shell_NotifyIconW(NIM_DELETE,&ni);releasePanel();DestroyWindow(hwnd);
 if(offIcon)DestroyIcon(offIcon);
 if(onIcon)DestroyIcon(onIcon);
 CloseHandle(verify);CloseHandle(opened);return 0;
}
