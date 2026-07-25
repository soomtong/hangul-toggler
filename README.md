# 한/영 토글러 (HangulToggler)

Windows 용 탭-홀드(tap-hold) 키매핑 엔진.
KMonad / QMK / Karabiner-Elements 의 **"짧게 누르면 A, 길게 누르거나 다른 키와 함께 누르면 B"** 모델을
Windows 에서 구현했습니다.

날개셋 같은 3rd party 한글 입력기를 쓰면서 **CapsLock 이나 Ctrl 로 한/영을 전환**하고 싶을 때 쓰라고 만든 것입니다.

| 동작 | 결과 |
|---|---|
| CapsLock 짧게 | 한/영 |
| CapsLock 길게 (또는 다른 키와 조합) | Ctrl |
| 왼쪽 Ctrl 짧게 | 한/영 (옵션) |
| 오른쪽 Ctrl 짧게 | 한/영 (옵션) |
| Shift + CapsLock | 진짜 대소문자 잠금 (옵션) |

- 트레이 상주, 창 없음
- Windows 시작 시 자동 실행
- 완전 무료, 오픈소스 (MIT)

---

## 설치

### 설치 프로그램

`HangulToggler-<버전>-win-x64-setup.exe` 를 실행합니다.
관리자 권한이 필요 없고, 사용자 계정 폴더에 설치됩니다.

**[.NET 10 데스크톱 런타임](https://dotnet.microsoft.com/download/dotnet/10.0)** 이 필요합니다.
없으면 설치 프로그램이 알려주고 다운로드 페이지를 열어 줍니다.

런타임 설치가 번거로우면 `-standalone` 이 붙은 배포본을 쓰세요. 런타임이 통째로 들어 있습니다.

### 포터블

`HangulToggler-<버전>-win-x64-portable.zip` 을 원하는 폴더에 풀고 `HangulToggler.exe` 를 실행하면 됩니다.

---

## 사용법

트레이 아이콘을 **오른쪽 클릭**하면 모든 설정이 있습니다. **더블 클릭**하면 엔진을 켜고 끕니다.

| 하고 싶은 것 | 설정 |
|---|---|
| CapsLock 짧게로 한/영, 길게로 Ctrl | 기본값 그대로 |
| 오른쪽/왼쪽 Ctrl 로도 한/영 | 기본값 그대로 (둘 다 켜져 있음) |
| 한/영이 CapsLock 에서만 동작 | `왼쪽 Ctrl` / `오른쪽 Ctrl` 끄기 |
| 게임이나 특정 앱에서 잠시 끄기 | 트레이 더블 클릭 (또는 `엔진 사용` 해제) |
| 반응이 굼뜨거나 너무 예민함 | `홀드 판정 시간` 조절 |

### 홀드 판정 시간

이 시간 **안에** 떼면 탭(한/영), **넘기면** 홀드(Ctrl)입니다. 기본 300 ms.

- 한/영이 자꾸 Ctrl 로 새면 → **늘리세요** (350~400 ms)
- Ctrl 을 쓰려는데 한/영이 튀어나오면 → **줄이세요** (250 ms)

임계 시간과 무관하게, **다른 키를 함께 누르면 즉시 Ctrl 로 확정**됩니다.
`Caps+C` 를 아무리 빨리 눌러도 복사가 됩니다.

### 한/영이 안 먹을 때

트레이 메뉴 → **한/영 전송 방식** 을 다른 값으로 바꿔 보세요.
입력기마다 알아듣는 신호가 다릅니다.

| 방식 | 설명 |
|---|---|
| **VK_HANGUL** (기본) | 표준. 대부분의 환경에서 동작합니다. |
| **VK_HANGUL + 스캔코드 0xF2** | 가상 키가 아니라 실제 한/영 키의 스캔코드까지 같이 보냅니다. 저수준에서 스캔코드를 보는 입력기용. |
| **오른쪽 Alt** | 오른쪽 Alt 를 한/영으로 쓰는 구형 한글 키보드 레이아웃 방식. |
| **IME API** | `WM_IME_CONTROL` 로 포커스 창의 IME 변환 모드를 직접 뒤집습니다. 가장 확실하지만, 표준 IME 프로토콜을 따르지 않는 입력기에서는 무시될 수 있어 실패 시 자동으로 `VK_HANGUL` 로 넘어갑니다. |

> **참고 — 앱마다 한/영 상태가 따로입니다.**
> Windows IME 는 앱별로 한/영 상태를 따로 유지합니다. 어떤 방식을 쓰든 신호는 **현재 포커스된 앱에만** 전달되고,
> 다른 앱은 원래 상태를 그대로 유지합니다. 이건 Windows 의 설계이지 이 프로그램의 한계가 아닙니다.

### 알려진 제약

- **관리자 권한으로 실행 중인 창** 에서는 동작하지 않습니다. 저수준 키보드 후크는 자기보다 높은 권한의 프로세스 입력을 볼 수 없습니다.
  그런 앱에서도 쓰려면 `HangulToggler.exe` 를 **관리자 권한으로 실행**하세요.
- 다른 키 리매퍼(PowerToys Keyboard Manager, AutoHotkey 등)가 CapsLock/Ctrl 을 이미 가로채고 있으면 충돌할 수 있습니다.
- 설정은 `%APPDATA%\HangulToggler\config.json` 에 저장됩니다. (트레이 메뉴 → `설정 폴더 열기`)

---

## 만들어진 방식

두 언어를 각자 잘하는 곳에 씁니다.

```
src/HangulToggler.Core   (F#)  탭-홀드 상태기계 — 순수 함수, 부수효과 없음
src/HangulToggler.App    (C#)  Win32 후크 · 입력 합성 · WinForms 트레이 · 설정
tests/                   (F#)  상태기계 검증 (외부 패키지 없음)
```

**F# 코어.** 탭-홀드는 상태기계입니다. 판별 공용체(discriminated union)로 적으면
`match` 한 번에 끝나고, 컴파일러가 빠진 경우를 잡아 줍니다.

```fsharp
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
```

`Engine.step` 은 `(설정, 상태, 사건) → (다음 상태, 억제할지, 부수효과 목록)` 인 순수 함수입니다.
Win32 를 전혀 모르므로 그냥 값을 넣고 결과를 비교하는 것만으로 검증됩니다.

**C# 앱.** P/Invoke, `SetWindowsHookEx`, `SendInput`, WinForms `NotifyIcon`, 레지스트리 —
전부 C# 이 훨씬 자연스러운 영역입니다. C# 쪽은 F# 이 정의한 `IEffectSink` 를 구현해서
상태기계가 요청한 일을 실제로 수행합니다.

### 설계상 중요한 두 가지

**CapsLock 은 삼키고, Ctrl 은 흘려보냅니다.**
CapsLock 은 키다운을 통과시키는 순간 대소문자 잠금이 토글돼 버리므로 반드시 삼킨 뒤,
홀드로 확정되는 순간에 Ctrl 을 합성해 넣습니다.
반면 Ctrl 은 단독으로 눌렀다 떼도 어떤 앱에서도 부작용이 없기 때문에 원본을 그대로 흘려보내고
탭으로 판정될 때만 한/영을 덧붙입니다. 이쪽이 호환성이 훨씬 높습니다.

**조합 키는 한 묶음으로 다시 쏩니다.**
`Caps+C` 에서 Ctrl 다운을 따로 보내면 이미 흘러가고 있는 `C` 보다 뒤에 도착할 수 있습니다.
그래서 원본 `C` 를 억제하고 `[Ctrl 다운, C 다운]` 을 **한 번의 `SendInput` 호출**로 보냅니다.
순서가 보장됩니다.

그 밖에, 화면 잠금이나 `Ctrl+Alt+Del` 로 키업을 놓쳐 Ctrl 이 눌린 채 남는 것을 막으려고
1 초마다 실제 키 상태와 대조하는 워치독이 돕니다.

---

## 빌드

**필요한 것**

- .NET 10 SDK (또는 Visual Studio 2026 Community — `HangulToggler.slnx` 를 열면 바로 빌드됩니다)
- 설치 프로그램까지 만들려면 [Inno Setup 6](https://jrsoftware.org/isdl.php)
  (`winget install -e --id JRSoftware.InnoSetup`)

**배포 파일 만들기**

```powershell
.\build.ps1
```

`dist\` 에 포터블 zip 과 설치 프로그램이 생깁니다.

```powershell
.\build.ps1 -SelfContained          # .NET 런타임 없이 도는 배포본
.\build.ps1 -Runtime win-arm64      # ARM64
.\build.ps1 -Version 1.1.0
.\build.ps1 -NoInstaller -SkipTests # 빠른 확인용
```

**상태기계만 검증**

```powershell
dotnet run --project tests\HangulToggler.Core.Tests
```

**아이콘 다시 만들기** — `tools\make-icons.ps1` 이 `.ico` 를 생성합니다.
`System.Drawing` 이 필요해서 Windows PowerShell 5.1 로 돌려야 합니다.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools\make-icons.ps1
```

---

## 라이선스

MIT
