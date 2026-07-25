module HangulToggler.Core.Tests

open HangulToggler.Core

// 외부 테스트 프레임워크 없이 도는 최소 하네스.
// `dotnet run --project tests/HangulToggler.Core.Tests` 로 실행하고,
// 실패가 하나라도 있으면 종료 코드 1 을 돌려준다.

let mutable private failures = 0
let mutable private total = 0

let private check name condition =
    total <- total + 1

    if condition then
        printfn "  ok   %s" name
    else
        failures <- failures + 1
        printfn "  FAIL %s" name

let private checkEq name expected actual =
    total <- total + 1

    if expected = actual then
        printfn "  ok   %s" name
    else
        failures <- failures + 1
        printfn "  FAIL %s\n         기대: %A\n         실제: %A" name expected actual

let private cfg = EngineConfig.Default

/// 사건들을 차례로 먹이고 (최종 상태, 마지막 판정, 전체 부수효과) 를 돌려준다.
let private drive (config: EngineConfig) (inputs: EngineInput list) =
    inputs
    |> List.fold
        (fun (state, _, acc) input ->
            let r = Engine.step (config, state, input)
            r.NextState, r.Verdict, acc @ r.Effects)
        (EngineState.Initial, Forward, [])

let private effectsOf config inputs =
    let _, _, effects = drive config inputs
    effects

[<EntryPoint>]
let main _ =
    printfn "HangulToggler.Core 상태기계 검증\n"

    printfn "CapsLock"

    // 짧게 눌렀다 떼면 한/영.
    let capsTap =
        effectsOf cfg [ TriggerDown(Caps, 1000L, false); TriggerUp(Caps, 1120L) ]

    check "탭 → 한/영 전송" (List.contains SendHangulToggle capsTap)
    check "탭 → Ctrl 은 합성하지 않음" (not (List.contains SendCtrlDown capsTap))

    // CapsLock 은 눌림/뗌 모두 삼켜야 대소문자 잠금이 토글되지 않는다.
    let downResult = Engine.step (cfg, EngineState.Initial, TriggerDown(Caps, 0L, false))
    checkEq "키다운은 항상 억제" Suppress downResult.Verdict

    let upResult = Engine.step (cfg, downResult.NextState, TriggerUp(Caps, 100L))
    checkEq "키업도 항상 억제" Suppress upResult.Verdict

    // 임계 시간을 넘겨 떼면 탭이 아니다.
    let capsSlow =
        effectsOf cfg [ TriggerDown(Caps, 0L, false); TriggerUp(Caps, 500L) ]

    check "임계 초과 후 뗌 → 한/영 없음" (not (List.contains SendHangulToggle capsSlow))

    // 타이머가 울리면 Ctrl 로 확정.
    let capsHold =
        effectsOf cfg [ TriggerDown(Caps, 0L, false); HoldTimerElapsed Caps; TriggerUp(Caps, 900L) ]

    check "홀드 → Ctrl 다운" (List.contains SendCtrlDown capsHold)
    check "홀드 해제 → Ctrl 업" (List.contains SendCtrlUp capsHold)
    check "홀드 → 한/영 없음" (not (List.contains SendHangulToggle capsHold))

    // 다른 키가 끼어들면 임계 시간 전이라도 즉시 Ctrl 조합.
    let capsCombo =
        effectsOf cfg [ TriggerDown(Caps, 0L, false); OtherKeyDown(0x43, 0x2E, false) ]

    let withoutTimers effects =
        effects
        |> List.filter (fun e ->
            match e with
            | ArmHoldTimer _
            | DisarmHoldTimer _ -> false
            | _ -> true)

    checkEq
        "Caps+C → [Ctrl 다운; C 재전송] 순서"
        [ SendCtrlDown; ResendKey(0x43, 0x2E, false) ]
        (withoutTimers capsCombo)

    let comboVerdict =
        let s1 = Engine.step (cfg, EngineState.Initial, TriggerDown(Caps, 0L, false))
        Engine.step (cfg, s1.NextState, OtherKeyDown(0x43, 0x2E, false))

    checkEq "조합 시 원본 키는 억제 (재전송으로 대체)" Suppress comboVerdict.Verdict

    // 조합 후 Caps 를 떼면 한/영이 나가면 안 된다.
    let comboRelease =
        effectsOf
            cfg
            [ TriggerDown(Caps, 0L, false)
              OtherKeyDown(0x43, 0x2E, false)
              TriggerUp(Caps, 150L) ]

    check "조합 후 뗌 → 한/영 없음" (not (List.contains SendHangulToggle comboRelease))
    check "조합 후 뗌 → Ctrl 업" (List.contains SendCtrlUp comboRelease)

    // 키보드 자동 반복은 상태를 흔들지 않는다.
    let autoRepeat =
        effectsOf
            cfg
            [ TriggerDown(Caps, 0L, false)
              TriggerDown(Caps, 50L, false)
              TriggerDown(Caps, 100L, false)
              TriggerUp(Caps, 150L) ]

    checkEq
        "자동 반복 중 타이머는 한 번만 건다"
        1
        (autoRepeat
         |> List.filter (fun e -> e = ArmHoldTimer(Caps, cfg.ThresholdMs))
         |> List.length)

    check "자동 반복 후에도 탭 판정 유지" (List.contains SendHangulToggle autoRepeat)

    // Shift+CapsLock 은 진짜 대소문자 잠금.
    let shiftCaps = effectsOf cfg [ TriggerDown(Caps, 0L, true) ]
    check "Shift+Caps → 실제 CapsLock 토글" (List.contains SendCapsLockToggle shiftCaps)
    check "Shift+Caps → 홀드 타이머 없음" (not (List.contains (ArmHoldTimer(Caps, cfg.ThresholdMs)) shiftCaps))

    let noShiftCaps = effectsOf { cfg with ShiftCapsTogglesCapsLock = false } [ TriggerDown(Caps, 0L, true) ]
    check "옵션을 끄면 Shift+Caps 도 평소대로" (not (List.contains SendCapsLockToggle noShiftCaps))

    printfn "\nCtrl"

    // Ctrl 은 원본을 그대로 흘려보낸다. 탭일 때만 한/영을 덧붙인다.
    let ctrlDown = Engine.step (cfg, EngineState.Initial, TriggerDown(LeftCtrl, 0L, false))
    checkEq "Ctrl 키다운은 통과" Forward ctrlDown.Verdict
    checkEq "Ctrl 키다운은 Ctrl 을 합성하지 않음" [] ctrlDown.Effects

    let ctrlTap =
        effectsOf cfg [ TriggerDown(LeftCtrl, 0L, false); TriggerUp(LeftCtrl, 120L) ]

    check "Ctrl 탭 → 한/영 전송" (List.contains SendHangulToggle ctrlTap)

    let ctrlUp =
        let s1 = Engine.step (cfg, EngineState.Initial, TriggerDown(LeftCtrl, 0L, false))
        Engine.step (cfg, s1.NextState, TriggerUp(LeftCtrl, 120L))

    checkEq "Ctrl 키업도 통과" Forward ctrlUp.Verdict

    let ctrlCombo =
        effectsOf
            cfg
            [ TriggerDown(LeftCtrl, 0L, false)
              OtherKeyDown(0x43, 0x2E, false)
              TriggerUp(LeftCtrl, 120L) ]

    check "Ctrl+C → 한/영 없음" (not (List.contains SendHangulToggle ctrlCombo))
    check "Ctrl+C → 재전송 없음" (ctrlCombo |> List.forall (fun e -> match e with ResendKey _ -> false | _ -> true))

    let ctrlComboKey =
        let s1 = Engine.step (cfg, EngineState.Initial, TriggerDown(LeftCtrl, 0L, false))
        Engine.step (cfg, s1.NextState, OtherKeyDown(0x43, 0x2E, false))

    checkEq "Ctrl 눌린 채 다른 키는 그대로 통과" Forward ctrlComboKey.Verdict

    let ctrlLong =
        effectsOf cfg [ TriggerDown(RightCtrl, 0L, false); TriggerUp(RightCtrl, 700L) ]

    check "오른쪽 Ctrl 길게 → 한/영 없음" (not (List.contains SendHangulToggle ctrlLong))

    let rightCtrlTap =
        effectsOf cfg [ TriggerDown(RightCtrl, 0L, false); TriggerUp(RightCtrl, 100L) ]

    check "오른쪽 Ctrl 탭 → 한/영 전송" (List.contains SendHangulToggle rightCtrlTap)

    printfn "\n복구"

    // 홀드 중 Reset 이 들어오면 Ctrl 을 반드시 떼야 한다.
    let resetWhileHeld =
        effectsOf cfg [ TriggerDown(Caps, 0L, false); HoldTimerElapsed Caps; Reset ]

    check "홀드 중 Reset → Ctrl 업" (List.contains SendCtrlUp resetWhileHeld)

    let resetState, _, _ =
        drive cfg [ TriggerDown(Caps, 0L, false); HoldTimerElapsed Caps; Reset ]

    checkEq "Reset 후 상태 초기화" EngineState.Initial resetState

    let idleReset = effectsOf cfg [ Reset ]
    check "평상시 Reset 은 Ctrl 을 떼지 않음" (not (List.contains SendCtrlUp idleReset))

    // 키업을 놓친 상황을 워치독이 알아볼 수 있어야 한다.
    let heldState, _, _ = drive cfg [ TriggerDown(Caps, 0L, false) ]
    checkEq "눌린 키 추적" [ Caps ] heldState.HeldKeys
    let releasedState, _, _ =
        drive cfg [ TriggerDown(Caps, 0L, false); TriggerUp(Caps, 50L) ]

    check "뗀 뒤에는 추적 목록이 빔" (List.isEmpty releasedState.HeldKeys)

    // 워치독은 매 초 도는 대신 이 속성들만 본다. 목록과 답이 갈리면 안 된다.
    check "AnyHeld: 눌려 있으면 참" heldState.AnyHeld
    check "AnyHeld: 다 뗐으면 거짓" (not releasedState.AnyHeld)
    check "AnyHeld: 초기 상태는 거짓" (not EngineState.Initial.AnyHeld)

    let bothCtrl, _, _ =
        drive cfg [ TriggerDown(LeftCtrl, 0L, false); TriggerDown(RightCtrl, 10L, false) ]

    check "키별 눌림 여부 — Caps" (not bothCtrl.CapsHeld)
    check "키별 눌림 여부 — 왼쪽 Ctrl" bothCtrl.LeftCtrlHeld
    check "키별 눌림 여부 — 오른쪽 Ctrl" bothCtrl.RightCtrlHeld
    checkEq "키별 눌림 여부는 추적 목록과 일치" [ LeftCtrl; RightCtrl ] bothCtrl.HeldKeys

    // 트리거별 배열을 색인하는 데 쓰므로 순서가 고정이어야 한다.
    checkEq "트리거 색인은 Caps→0, LCtrl→1, RCtrl→2" [ 0; 1; 2 ] (Engine.allKeys |> List.map (fun k -> k.Index))

    printfn "\n%d개 중 %d개 통과, %d개 실패" total (total - failures) failures
    if failures = 0 then 0 else 1
