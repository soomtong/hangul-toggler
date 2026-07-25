# 재작성 프롬프트

이 파일 하나만 코딩 에이전트에게 주면 이 저장소를 처음부터 다시 만들 수 있도록 쓴 명세다.
아래 `---` 부터 끝까지가 프롬프트 본문이다.

---

## 만들 것

Windows 용 **탭-홀드(tap-hold) 키매핑 엔진**을 처음부터 만들어라.
KMonad / QMK / Karabiner-Elements 의 *"짧게 누르면 A, 길게 누르거나 다른 키와 함께 누르면 B"* 모델을
Windows 에서 구현하는 것이다.

동기: 사용자는 Windows 11 에서 **날개셋 한글 입력기**를 쓰는데, 한/영 전환을 CapsLock 과 Ctrl 로 하고 싶다.

| 동작 | 결과 |
|---|---|
| CapsLock 짧게 | 한/영 토글 |
| CapsLock 길게 (또는 다른 키와 조합) | Ctrl |
| 왼쪽 Ctrl 짧게 | 한/영 토글 (끌 수 있어야 함) |
| 오른쪽 Ctrl 짧게 | 한/영 토글 (끌 수 있어야 함) |
| Shift + CapsLock | 진짜 대소문자 잠금 (끌 수 있어야 함) |

- 창 없이 **트레이 상주**. 모든 설정은 트레이 컨텍스트 메뉴에서.
- Windows 시작 시 자동 실행 옵션.
- 게임 등에서 잠시 끌 수 있는 일시정지.
- 홀드 판정 임계 시간 조절 (기본 300 ms, 250~500 ms 범위를 메뉴로 제공).
- 완전 무료, 오픈소스(MIT), 애플리케이션 아이콘과 트레이 아이콘 포함.
- 마지막에 **쉽게 설치할 수 있는 배포 파일**까지 만들 것.

## 기술 스택

- **.NET 10**, Windows 10/11. Visual Studio 2026 Community 에서 바로 열려야 한다.
- 실행에는 .NET 10 **데스크톱** 런타임이 필요하다 (WinForms 를 쓰므로).
- **F# 과 C# 을 함께 쓰는 프로젝트로 구성한다.** 각 언어를 잘하는 곳에 배치하라.

```
src/HangulToggler.Core   (F#)  탭-홀드 상태기계 — 순수 함수, 부수효과 없음
src/HangulToggler.App    (C#)  Win32 후크 · 입력 합성 · WinForms 트레이 · 설정 · 레지스트리
tests/                   (F#)  상태기계 검증
```

### F# 코어

탭-홀드는 상태기계다. 판별 공용체(discriminated union)로 적으면 `match` 한 번에 전이가 끝나고,
컴파일러가 빠진 경우를 잡아 준다. 대략 이런 모양으로 만들어라.

```fsharp
type TriggerKey = Caps | LeftCtrl | RightCtrl

type Resolution =
    | Undecided      // 아직 탭인지 홀드인지 모름
    | HoldEngaged    // 홀드 확정, Ctrl 다운을 이미 합성함
    | Cancelled      // 탭 후보 탈락

type Phase =
    | Released
    | Held of PressedAt: int64 * Resolution: Resolution

type EngineInput =
    | TriggerDown of Key: TriggerKey * Now: int64 * ShiftDown: bool
    | TriggerUp   of Key: TriggerKey * Now: int64
    | OtherKeyDown of Vk: int * Scan: int * Extended: bool
    | HoldTimerElapsed of Key: TriggerKey
    | Reset

type Effect =
    | SendCtrlDown | SendCtrlUp | SendHangulToggle | SendCapsLockToggle
    | ResendKey of Vk: int * Scan: int * Extended: bool
    | ArmHoldTimer of Key: TriggerKey * DelayMs: int
    | DisarmHoldTimer of Key: TriggerKey

type Verdict = Suppress | Forward
```

핵심 함수는 `(설정, 상태, 사건) → (다음 상태, 억제 여부, 부수효과 목록)` 인 **순수 함수**여야 한다.
Win32 를 전혀 몰라야 하고, 그래야 값만 넣고 결과를 비교하는 것으로 검증된다.

C# 이 부수효과를 수행할 수 있게 **F# 쪽에 `IEffectSink` 인터페이스를 선언**하고,
`Effect list` 를 받아 sink 메서드로 흘려보내는 `applyEffects` 를 함께 두어라.
C# 에서 부르기 쉽도록 공개 함수는 커리 형태가 아니라 **튜플 인자**로 정의하고 `[<CompiledName>]` 을 붙여라.

### C# 앱

P/Invoke(`SetWindowsHookEx`, `SendInput`, `imm32`), WinForms `NotifyIcon`, 레지스트리, JSON 설정 —
전부 C# 이 훨씬 자연스러운 영역이다. C# 클래스가 F# 의 `IEffectSink` 를 구현하게 하라.

## 반드시 지켜야 할 설계 (여기가 이 프로그램의 전부다)

### 1. CapsLock 은 삼키고, Ctrl 은 흘려보낸다

두 트리거의 처리 방식이 **달라야 한다**. 같게 만들면 반드시 문제가 생긴다.

- **CapsLock — 삼킴(swallow).** 키다운을 OS 로 흘려보내는 순간 대소문자 잠금이 토글돼 버린다.
  그러니 키다운·키업을 **항상 억제**하고, 홀드로 확정되는 순간에만 Ctrl 을 합성해 넣는다.
- **Ctrl — 통과(passthrough).** Ctrl 은 단독으로 눌렀다 떼도 어떤 앱에서도 부작용이 없다.
  그러니 원본을 **그대로 흘려보내고**, 탭으로 판정될 때만 한/영을 덧붙인다.
  삼켰다가 다시 합성하는 방식보다 호환성이 압도적으로 높다.

### 2. 조합 키는 한 묶음으로 다시 쏜다

`Caps+C` 에서 Ctrl 다운을 `SendInput` 으로 따로 보내면, 이미 후크를 통과해 흘러가고 있는 `C` 보다
**뒤에 도착할 수 있다.** 그러면 복사가 안 된다.

해결: 끼어든 원본 키(`C`)를 **억제**하고, `[Ctrl 다운, C 다운]` 을 **한 번의 `SendInput` 호출**로 보낸다.
그래야 순서가 보장된다. 상태기계가 `ResendKey` 부수효과를 내도록 설계한 이유가 이것이다.
이때 원본의 **스캔코드와 확장 키 플래그(`LLKHF_EXTENDED`)를 그대로 실어야** 화살표 키 등이 깨지지 않는다.

임계 시간과 무관하게, **다른 키가 끼어든 순간 즉시 홀드로 확정**해야 한다.
`Caps+C` 를 아무리 빨리 눌러도 복사가 돼야 한다.

### 3. 우리가 만든 입력에는 표식을 달고, 락을 잡기 전에 걸러낸다

`SendInput` 으로 합성한 이벤트는 **다시 우리 후크로 들어온다.** `KEYBDINPUT.dwExtraInfo` 에
고유한 매직 값을 넣고, 후크 콜백 **맨 앞에서** 그 값을 확인해 즉시 통과시켜라.

이걸 락을 잡은 뒤에 확인하면 **교착이 난다.** 타이머 스레드가 락을 쥔 채 `SendInput` 을 부르면
그 이벤트는 후크 소유 스레드(UI 스레드)를 거치는데, 그 스레드가 같은 락을 기다리고 있을 수 있다.

같은 이유로 **상태 전이는 락 안에서, 실제 `SendInput` 호출은 락 밖에서** 해야 한다.
부수효과를 배치에 모아 두었다가 락을 놓은 뒤 한 번에 flush 하는 구조로 짜라.

### 4. 한/영 전송은 UI 스레드 큐에 넣어 미룬다

Ctrl 탭(통과 방식)에서 키업을 흘려보낸 **직후** 같은 후크 콜백 안에서 한/영을 쏘면
순서가 뒤집힐 수 있다. 시작 시 `SynchronizationContext` 를 잡아 두고 `Post` 로 미뤄서,
후크가 반환된 뒤에 실행되게 하라.

### 5. 눌린 채 남는 Ctrl 을 막는 워치독

화면 잠금, `Ctrl+Alt+Del`, 세션 전환 중에 키업을 놓치면 합성한 Ctrl 이 눌린 채 남아
컴퓨터를 못 쓰게 된다. 두 겹으로 막아라.

- **1 초 주기 워치독**: 엔진이 "눌려 있다"고 믿는 트리거가 실제로는 안 눌려 있으면 `Reset`.
- `SystemEvents.SessionSwitch`, 설정 변경, 엔진 정지, 종료 시에도 `Reset`.

`Reset` 은 합성해 둔 Ctrl 을 반드시 떼고 상태를 초기화해야 한다.

### 6. 한/영 전송 방식은 여러 개를 제공한다

입력기마다 알아듣는 신호가 다르다. **트레이 메뉴에서 고를 수 있게** 네 가지를 구현하라.

| 방식 | 구현 |
|---|---|
| `VK_HANGUL` (기본) | `SendInput` 으로 VK 0x15 합성 |
| `VK_HANGUL` + 스캔코드 | 위에 실제 한/영 키 스캔코드 `0xF2` 를 함께 실음 |
| 오른쪽 Alt | `VK_RMENU`(0xA5) + 스캔코드 `0x38` + 확장 플래그 |
| IME API | `GetForegroundWindow` → `ImmGetDefaultIMEWnd` → `WM_IME_CONTROL`(0x0283) 로 `IMC_GETCONVERSIONMODE` 를 읽어 `IME_CMODE_NATIVE`(0x1) 비트를 뒤집어 `IMC_SETCONVERSIONMODE` 로 쓴다. `SendMessageTimeout` 을 쓰고, 실패하면 `VK_HANGUL` 로 폴백 |

README 에 다음을 명시하라: **Windows IME 는 앱별로 한/영 상태를 따로 유지한다.**
어떤 방식이든 신호는 현재 포커스된 앱에만 전달되고 다른 앱은 원래 상태를 유지한다.
이건 Windows 의 설계이지 이 프로그램의 한계가 아니다.
그리고 날개셋 같은 3rd party 입력기는 표준 IME 프로토콜을 따르지 않아
cross-process `ImmSetOpenStatus` / IME API 를 무시할 수 있다.

## 트레이 UI

컨텍스트 메뉴(오른쪽 클릭)에 전부 넣는다. 별도 설정 창은 만들지 마라. 더블 클릭은 엔진 on/off.

```
한/영 토글러 v1.0.0        (비활성 헤더)
──────────────
☑ 엔진 사용 중
──────────────
☑ CapsLock  ―  탭: 한/영,  홀드: Ctrl
☑ 왼쪽 Ctrl  ―  탭: 한/영
☑ 오른쪽 Ctrl  ―  탭: 한/영
☑ Shift+CapsLock 은 진짜 CapsLock
──────────────
   홀드 판정 시간 (300 ms)  ▸  200 / 250 / 300 / 350 / 400 / 500
   한/영 전송 방식           ▸  VK_HANGUL / +스캔코드 / 오른쪽 Alt / IME API
──────────────
☑ Windows 시작 시 자동 실행
   설정 폴더 열기
   정보...
──────────────
   종료
```

- 체크 상태는 메뉴 `Opening` 이벤트에서 갱신한다.
- 일시정지 상태에서는 트레이 아이콘을 회색 아이콘으로 바꾼다.
- 설정은 `%APPDATA%\HangulToggler\config.json` 에 저장. 파일이 깨져 있으면 조용히 기본값으로 돌아간다.
- 자동 실행은 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. 관리자 권한이 필요 없다.
- 이름 있는 뮤텍스로 단일 인스턴스를 보장한다.

## 아이콘

`.ico` 를 생성하는 **PowerShell 스크립트**(`tools/make-icons.ps1`)를 작성해서 만들어라.
바이너리를 손으로 넣지 말고 재생성 가능하게 할 것.

- 세 개: `app.ico`(앱), `tray-active.ico`, `tray-paused.ico`.
- 파란 그라디언트 둥근 사각형에 흰 "한" 글자. 일시정지용은 회색조에 흐린 글자.
- 글자는 `GraphicsPath.AddString` 으로 **벡터 경로**를 만든 뒤 대상 사각형에 맞게 스케일하라.
  폰트 크기를 크기별로 찍으면 16px 에서 뭉개진다.
- 여러 크기를 담아라 (16/20/24/32/40/48/64, 앱 아이콘은 128/256 까지).
- 트레이 아이콘은 16px 에서 읽혀야 하니 앱 아이콘보다 여백을 줄여 글자를 크게.

## 배포

`build.ps1` 하나로 끝나야 한다.

```powershell
.\build.ps1                          # 프레임워크 의존 빌드 + 포터블 zip + 설치 프로그램
.\build.ps1 -SelfContained           # .NET 런타임 없이 도는 배포본
.\build.ps1 -Runtime win-arm64
.\build.ps1 -Version 1.1.0 -SkipTests -NoInstaller
```

- 아이콘이 없으면 먼저 생성하고, 테스트를 돌린 뒤, `dotnet publish` 하고, zip 으로 묶고, 설치 프로그램을 만든다.
- 게시 결과에서 `*.pdb`, `*.xml` 은 제거한다.
- **Inno Setup 6** 로 설치 프로그램을 만든다. `ISCC.exe` 를 못 찾으면 경고만 남기고 zip 까지는 만들어라.
- 설치 프로그램 요건:
  - `PrivilegesRequired=lowest` — 관리자 권한 없이 사용자 폴더에 설치.
  - `AppMutex` 에 단일 인스턴스 뮤텍스 이름을 넣어 실행 중이면 종료를 안내.
  - 한국어/영어 두 언어.
  - 선택 작업: 자동 실행 등록, 바탕화면 바로 가기.
  - `[Code]` 에서 **.NET 10 데스크톱 런타임 존재를 확인**하고, 없으면 다운로드 페이지를 열고 중단.
    self-contained 빌드일 때는 이 검사를 건너뛰도록 `/D` 정의로 제어.
  - 제거 시 사용자 설정(`%APPDATA%`)은 남긴다.

## 검증

**상태기계 단위 검증** — 외부 테스트 패키지 없이, 실패 건수를 종료 코드로 돌려주는
F# 콘솔 프로젝트로 충분하다. 최소한 아래를 덮어라.

- Caps 탭 → 한/영 전송, Ctrl 합성 없음
- Caps 키다운·키업은 **항상** 억제
- 임계 시간 초과 후 뗌 → 한/영 없음
- 홀드 타이머 → Ctrl 다운, 뗌 → Ctrl 업, 한/영 없음
- `Caps+C` → 부수효과가 정확히 `[SendCtrlDown; ResendKey]` **순서**, 원본은 억제
- 조합 후 뗌 → 한/영 없음 + Ctrl 업
- 자동 반복(키를 누르고 있을 때 반복 키다운) → 타이머는 한 번만 걸리고 탭 판정 유지
- Shift+Caps → 실제 CapsLock 토글, 옵션 끄면 평소대로
- Ctrl 키다운/키업은 통과, 탭이면 한/영, 조합이면 한/영 없음
- 홀드 중 `Reset` → Ctrl 업 + 상태 초기화

**실기 검증** — 여기서 멈추지 마라. 앱을 실제로 띄우고 `keybd_event` 로 입력을 합성해
아래를 확인하는 PowerShell 스크립트를 돌려라. (합성 입력에는 우리 표식이 없으니 후크가 정상 처리한다.)

- 기준선: 앱이 없을 때 Caps 탭이 대소문자 잠금을 토글한다 — 측정 방법 자체를 먼저 검증
- 앱 실행 중 Caps 짧게 → 대소문자 잠금이 **안 바뀐다** (억제 확인)
- Caps 길게 → `GetAsyncKeyState(VK_CONTROL)` 이 눌림, 떼면 풀림
- Shift+Caps → 대소문자 잠금이 **바뀐다**
- 테스트가 바꾼 상태는 원상 복구할 것

**설치 프로그램 검증** — 격리된 폴더에 `/VERYSILENT /NOICONS /TASKS= /DIR=<임시폴더>` 로 설치해
파일 배치를 확인하고, `unins000.exe /VERYSILENT` 로 제거해 잔여물이 없는지 확인하라.

한/영이 실제로 날개셋에 전달되는지는 사람이 직접 눌러 봐야 한다. **확인했다고 말하지 말고**,
README 와 최종 보고에 검증되지 않은 부분으로 명시하라.

## 미리 알아둘 함정

이걸 모르면 시간을 버린다.

1. **F# 타입 이름이 C# 네임스페이스와 충돌한다.** DU 를 `Input` 이라고 지으면
   C# 의 `HangulToggler.App.Input` 네임스페이스와 부딪혀 `CS0118` 이 난다. `EngineInput` 처럼 지어라.
2. **`System.Drawing.Icon` 은 PNG 압축 ICO 엔트리를 못 읽는다.** `.ico` 를 만들 때
   256px 만 PNG 로 하고 나머지는 **32bpp BGRA DIB 엔트리**(BITMAPINFOHEADER + XOR + AND 마스크)로 써라.
   헤더 높이는 XOR+AND 를 합쳐 **두 배**로 적고, XOR 픽셀은 **아래에서 위로** 저장하며,
   AND 마스크는 0 으로 채우되 행을 4 바이트 정렬한다.
3. **한글이 든 `.ps1` 은 UTF-8 BOM 으로 저장해야 한다.** `System.Drawing` 때문에 아이콘 스크립트는
   Windows PowerShell 5.1(`powershell.exe`)로 돌려야 하는데, 5.1 은 BOM 이 없으면 ANSI 로 읽어
   주석의 한글이 깨지면서 **엉뚱한 줄에서 구문 오류**가 난다.
4. **`ContextMenuStrip.ShowImageMargin = false` 로 두면 체크 표시가 안 보인다.** 기본값을 유지하라.
5. **`ApplicationContext` 생성자에서 `ExitThread()` 를 부르지 마라.** `Application.Run` 전에 부르면
   루프가 빠져나오지 못한다. 실패 플래그를 노출하고 `Program` 이 `Run` 을 건너뛰게 하라.
6. **후크를 걸기 전에 설정을 먼저 반영하라.** 안 그러면 기본값으로 동작하는 순간이 생긴다.
7. **`app.manifest` 에 DPI 설정을 넣으면 `WFO0003` 경고가 난다.** DPI 는 `Application.SetHighDpiMode` 로 하고,
   매니페스트에는 `asInvoker` 와 `supportedOS` 만 남겨라.
8. **.NET 10 의 `dotnet new sln` 은 `.slnx` 를 만든다.** README 에 파일명을 적을 때 확인할 것.
9. **winget 으로 설치한 Inno Setup 은 `%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe` 에 있다.**
   `Program Files` 만 뒤지면 못 찾는다.
10. **`GetKeyState` 는 메시지를 안 도는 스레드에서 값이 낡는다.** 테스트에서 대소문자 잠금 상태를 읽을 때는
    `Application.DoEvents()` 로 한 번 돌린 뒤 `Control.IsKeyLocked` 를 쓰면 잘 맞는다.

## 문서

`README.md` 를 한국어로 쓴다. 설치·사용법·홀드 판정 시간 조절 요령·한/영이 안 먹을 때의 대처·
알려진 제약(관리자 권한 창에서는 저수준 후크가 동작하지 않는다, 다른 리매퍼와 충돌 가능)·
빌드 방법·그리고 **왜 이렇게 설계했는지**(위 "반드시 지켜야 할 설계")를 담아라.

`LICENSE` 는 MIT.

## 작업 방식

- 만들면서 **실제로 빌드하고 실행해서 확인**하라. 코드를 써 놓고 된다고 말하지 마라.
- 검증하지 못한 부분은 검증했다고 하지 말고 그대로 밝혀라.
- 사용자 PC 에 새 도구(Inno Setup 등)를 설치해야 하면 먼저 물어라.
