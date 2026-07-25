namespace HangulToggler.Core

/// 탭-홀드 동작을 부여할 물리 키.
type TriggerKey =
    | Caps
    | LeftCtrl
    | RightCtrl

    member this.VirtualKey =
        match this with
        | Caps -> 0x14 // VK_CAPITAL
        | LeftCtrl -> 0xA2 // VK_LCONTROL
        | RightCtrl -> 0xA3 // VK_RCONTROL

/// 트리거 키의 원본 이벤트를 어떻게 다룰지.
type TriggerStyle =
    /// 키다운을 삼키고, 홀드로 판정되는 순간에만 Ctrl 을 합성해 넣는다.
    /// CapsLock 은 흘려보내는 순간 실제 대소문자 잠금이 토글되므로 반드시 이 방식.
    | Swallow
    /// 원본을 그대로 흘려보내고, 탭으로 판정되면 한/영 토글만 덧붙인다.
    /// Ctrl 단독 누름은 어떤 앱에서도 부작용이 없으므로 이 방식이 호환성이 가장 높다.
    | Passthrough

/// 눌려 있는 트리거 키의 판정 결과.
type Resolution =
    /// 아직 탭인지 홀드인지 모름.
    | Undecided
    /// 홀드로 확정되어 Ctrl 다운을 이미 합성해 넣었음.
    | HoldEngaged
    /// 탭 후보에서 탈락 (다른 키가 끼어들었거나 임계 시간 초과).
    | Cancelled

/// 트리거 키 하나의 상태.
type Phase =
    | Released
    | Held of PressedAt: int64 * Resolution: Resolution

/// 상태기계에 들어오는 사건.
type EngineInput =
    | TriggerDown of Key: TriggerKey * Now: int64 * ShiftDown: bool
    | TriggerUp of Key: TriggerKey * Now: int64
    | OtherKeyDown of Vk: int * Scan: int * Extended: bool
    | HoldTimerElapsed of Key: TriggerKey
    /// 엔진 정지/설정 변경/키 유실 감지 시 모든 상태를 안전하게 되돌린다.
    | Reset

/// 상태기계가 바깥세상에 요청하는 부수효과.
type Effect =
    | SendCtrlDown
    | SendCtrlUp
    | SendHangulToggle
    | SendCapsLockToggle
    | ResendKey of Vk: int * Scan: int * Extended: bool
    | ArmHoldTimer of Key: TriggerKey * DelayMs: int
    | DisarmHoldTimer of Key: TriggerKey

/// 원본 키 이벤트를 OS 로 흘려보낼지 여부.
type Verdict =
    | Suppress
    | Forward

type EngineConfig =
    { ThresholdMs: int
      CapsEnabled: bool
      LeftCtrlEnabled: bool
      RightCtrlEnabled: bool
      ShiftCapsTogglesCapsLock: bool }

    member this.IsEnabled(key: TriggerKey) =
        match key with
        | Caps -> this.CapsEnabled
        | LeftCtrl -> this.LeftCtrlEnabled
        | RightCtrl -> this.RightCtrlEnabled

    member _.StyleOf(key: TriggerKey) =
        match key with
        | Caps -> Swallow
        | LeftCtrl
        | RightCtrl -> Passthrough

    static member Default =
        { ThresholdMs = 300
          CapsEnabled = true
          LeftCtrlEnabled = true
          RightCtrlEnabled = true
          ShiftCapsTogglesCapsLock = true }

type EngineState =
    { CapsPhase: Phase
      LeftCtrlPhase: Phase
      RightCtrlPhase: Phase }

    static member Initial =
        { CapsPhase = Released
          LeftCtrlPhase = Released
          RightCtrlPhase = Released }

    /// 엔진이 "눌려 있다"고 믿는 트리거 목록. 실제 물리 상태와 대조하는 워치독에 쓴다.
    member this.HeldKeys: TriggerKey list =
        [ if this.CapsPhase <> Released then Caps
          if this.LeftCtrlPhase <> Released then LeftCtrl
          if this.RightCtrlPhase <> Released then RightCtrl ]

type StepResult =
    { NextState: EngineState
      Verdict: Verdict
      Effects: Effect list }

    /// C# 쪽에서 후크 반환값으로 바로 쓰기 위한 편의 속성.
    member this.Suppress = (this.Verdict = Suppress)

/// 상태기계가 요청한 부수효과를 실제로 수행하는 쪽이 구현한다.
type IEffectSink =
    abstract member SendCtrlDown: unit -> unit
    abstract member SendCtrlUp: unit -> unit
    abstract member SendHangulToggle: unit -> unit
    abstract member SendCapsLockToggle: unit -> unit
    abstract member ResendKey: vk: int * scan: int * extended: bool -> unit
    abstract member ArmHoldTimer: key: TriggerKey * delayMs: int -> unit
    abstract member DisarmHoldTimer: key: TriggerKey -> unit

module Engine =

    let allKeys = [ Caps; LeftCtrl; RightCtrl ]

    let private phaseOf (state: EngineState) key =
        match key with
        | Caps -> state.CapsPhase
        | LeftCtrl -> state.LeftCtrlPhase
        | RightCtrl -> state.RightCtrlPhase

    let private withPhase (state: EngineState) key phase =
        match key with
        | Caps -> { state with CapsPhase = phase }
        | LeftCtrl -> { state with LeftCtrlPhase = phase }
        | RightCtrl -> { state with RightCtrlPhase = phase }

    let private isUndecided state key =
        match phaseOf state key with
        | Held(_, Undecided) -> true
        | _ -> false

    /// 새로운 키 입력이 끼어들었으므로, 아직 판정되지 않은 다른 트리거들의
    /// 탭 후보 자격을 정리한다.
    /// 반환: (다음 상태, 부수효과, Ctrl 다운 합성이 필요한가)
    let private resolvePending (cfg: EngineConfig) (state: EngineState) (except: TriggerKey list) =
        let pending =
            allKeys
            |> List.filter (fun k -> not (List.contains k except))
            |> List.filter (isUndecided state)

        let nextState =
            pending
            |> List.fold
                (fun st k ->
                    match phaseOf st k with
                    | Held(pressedAt, Undecided) ->
                        let resolution =
                            match cfg.StyleOf k with
                            | Swallow -> HoldEngaged
                            | Passthrough -> Cancelled

                        withPhase st k (Held(pressedAt, resolution))
                    | _ -> st)
                state

        let needsCtrlDown = pending |> List.exists (fun k -> cfg.StyleOf k = Swallow)
        nextState, (pending |> List.map DisarmHoldTimer), needsCtrlDown

    let private result state verdict effects =
        { NextState = state
          Verdict = verdict
          Effects = effects }

    /// 상태기계 본체. 순수 함수 — 컴파일러가 모든 조합을 검사한다.
    [<CompiledName("Step")>]
    let step (cfg: EngineConfig, state: EngineState, input: EngineInput) : StepResult =
        match input with

        | Reset ->
            let releases =
                allKeys
                |> List.collect (fun k ->
                    match phaseOf state k with
                    | Held(_, HoldEngaged) -> [ SendCtrlUp ]
                    | _ -> [])

            let disarms = allKeys |> List.map DisarmHoldTimer
            result EngineState.Initial Forward (disarms @ releases)

        | TriggerDown(key, now, shiftDown) ->
            let style = cfg.StyleOf key

            match phaseOf state key with
            // 키보드 자동 반복 — 상태를 바꾸지 않는다.
            | Held _ ->
                result
                    state
                    (match style with
                     | Swallow -> Suppress
                     | Passthrough -> Forward)
                    []

            | Released ->
                let cleared, clearFx, needsCtrl = resolvePending cfg state [ key ]

                let carried =
                    if needsCtrl then clearFx @ [ SendCtrlDown ] else clearFx

                if key = Caps && shiftDown && cfg.ShiftCapsTogglesCapsLock then
                    // Shift+CapsLock 은 탭-홀드를 우회해 진짜 대소문자 잠금을 토글한다.
                    result cleared Suppress (carried @ [ SendCapsLockToggle ])
                else
                    let pressed = withPhase cleared key (Held(now, Undecided))

                    match style with
                    | Swallow -> result pressed Suppress (carried @ [ ArmHoldTimer(key, cfg.ThresholdMs) ])
                    | Passthrough -> result pressed Forward carried

        | TriggerUp(key, now) ->
            let style = cfg.StyleOf key

            let verdict =
                match style with
                | Swallow -> Suppress
                | Passthrough -> Forward

            match phaseOf state key with
            | Released -> result state verdict []
            | Held(pressedAt, resolution) ->
                let isTap = resolution = Undecided && (now - pressedAt) < int64 cfg.ThresholdMs

                let effects =
                    [ yield DisarmHoldTimer key
                      match resolution with
                      | HoldEngaged -> yield SendCtrlUp
                      | Undecided
                      | Cancelled -> ()
                      if isTap then
                          yield SendHangulToggle ]

                result (withPhase state key Released) verdict effects

        | HoldTimerElapsed key ->
            match phaseOf state key with
            | Held(pressedAt, Undecided) ->
                match cfg.StyleOf key with
                | Swallow -> result (withPhase state key (Held(pressedAt, HoldEngaged))) Suppress [ SendCtrlDown ]
                | Passthrough -> result (withPhase state key (Held(pressedAt, Cancelled))) Forward []
            | Held _
            | Released -> result state Forward []

        | OtherKeyDown(vk, scan, extended) ->
            let cleared, clearFx, needsCtrl = resolvePending cfg state []

            if needsCtrl then
                // 원본을 삼키고 [Ctrl 다운; 원본] 을 한 묶음으로 다시 쏜다.
                // 그래야 Ctrl 이 확실히 먼저 도착한다.
                result cleared Suppress (clearFx @ [ SendCtrlDown; ResendKey(vk, scan, extended) ])
            else
                result cleared Forward clearFx

    /// 부수효과 목록을 실제 수행자에게 넘긴다.
    [<CompiledName("ApplyEffects")>]
    let applyEffects (sink: IEffectSink, effects: Effect list) =
        for effect in effects do
            match effect with
            | SendCtrlDown -> sink.SendCtrlDown()
            | SendCtrlUp -> sink.SendCtrlUp()
            | SendHangulToggle -> sink.SendHangulToggle()
            | SendCapsLockToggle -> sink.SendCapsLockToggle()
            | ResendKey(vk, scan, extended) -> sink.ResendKey(vk, scan, extended)
            | ArmHoldTimer(key, delayMs) -> sink.ArmHoldTimer(key, delayMs)
            | DisarmHoldTimer key -> sink.DisarmHoldTimer key
