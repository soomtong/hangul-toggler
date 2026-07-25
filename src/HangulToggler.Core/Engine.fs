namespace HangulToggler.Core

/// 탭-홀드 동작을 부여할 물리 키.
[<Struct>]
type TriggerKey =
    | Caps
    | LeftCtrl
    | RightCtrl

    member this.VirtualKey =
        match this with
        | Caps -> 0x14 // VK_CAPITAL
        | LeftCtrl -> 0xA2 // VK_LCONTROL
        | RightCtrl -> 0xA3 // VK_RCONTROL

    /// 트리거별 배열을 색인할 때 쓰는 0-기반 번호.
    member this.Index =
        match this with
        | Caps -> 0
        | LeftCtrl -> 1
        | RightCtrl -> 2

/// 트리거 키의 원본 이벤트를 어떻게 다룰지.
[<Struct>]
type TriggerStyle =
    /// 키다운을 삼키고, 홀드로 판정되는 순간에만 Ctrl 을 합성해 넣는다.
    /// CapsLock 은 흘려보내는 순간 실제 대소문자 잠금이 토글되므로 반드시 이 방식.
    | Swallow
    /// 원본을 그대로 흘려보내고, 탭으로 판정되면 한/영 토글만 덧붙인다.
    /// Ctrl 단독 누름은 어떤 앱에서도 부작용이 없으므로 이 방식이 호환성이 가장 높다.
    | Passthrough

/// 눌려 있는 트리거 키의 판정 결과.
[<Struct>]
type Resolution =
    /// 아직 탭인지 홀드인지 모름.
    | Undecided
    /// 홀드로 확정되어 Ctrl 다운을 이미 합성해 넣었음.
    | HoldEngaged
    /// 탭 후보에서 탈락 (다른 키가 끼어들었거나 임계 시간 초과).
    | Cancelled

/// 트리거 키 하나의 상태.
[<Struct>]
type Phase =
    | Released
    | Held of PressedAt: int64 * Resolution: Resolution

/// 상태기계에 들어오는 사건.
/// 구조체 판별 공용체다 — 이 값은 모든 키다운마다 하나씩 만들어진다.
/// (구조체 공용체는 케이스별 필드 이름이 서로 겹치면 안 되므로 이름이 조금 길다.)
[<Struct>]
type EngineInput =
    | TriggerDown of DownKey: TriggerKey * DownAt: int64 * ShiftDown: bool
    | TriggerUp of UpKey: TriggerKey * UpAt: int64
    | OtherKeyDown of Vk: int * Scan: int * Extended: bool
    | HoldTimerElapsed of TimerKey: TriggerKey
    /// 엔진 정지/설정 변경/키 유실 감지 시 모든 상태를 안전하게 되돌린다.
    | Reset

/// 상태기계가 바깥세상에 요청하는 부수효과.
/// 참조 공용체로 둔다. 인자 없는 케이스는 F# 이 싱글턴으로 캐시하므로
/// 흔한 경로(SendCtrlDown/Up 등)에서는 할당이 없고, 리스트로 이어 붙이기도 쉽다.
type Effect =
    | SendCtrlDown
    | SendCtrlUp
    | SendHangulToggle
    | SendCapsLockToggle
    | ResendKey of Vk: int * Scan: int * Extended: bool
    | ArmHoldTimer of Key: TriggerKey * DelayMs: int
    | DisarmHoldTimer of Key: TriggerKey

/// 원본 키 이벤트를 OS 로 흘려보낼지 여부.
[<Struct>]
type Verdict =
    | Suppress
    | Forward

[<Struct>]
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

[<Struct>]
type EngineState =
    { CapsPhase: Phase
      LeftCtrlPhase: Phase
      RightCtrlPhase: Phase }

    static member Initial =
        { CapsPhase = Released
          LeftCtrlPhase = Released
          RightCtrlPhase = Released }

    /// 눌려 있다고 믿는 트리거가 하나라도 있는가. 워치독이 평소에 곧장 빠져나가는 데 쓴다.
    member this.AnyHeld =
        match this.CapsPhase, this.LeftCtrlPhase, this.RightCtrlPhase with
        | Released, Released, Released -> false
        | _ -> true

    member this.CapsHeld =
        match this.CapsPhase with
        | Released -> false
        | Held _ -> true

    member this.LeftCtrlHeld =
        match this.LeftCtrlPhase with
        | Released -> false
        | Held _ -> true

    member this.RightCtrlHeld =
        match this.RightCtrlPhase with
        | Released -> false
        | Held _ -> true

    /// 엔진이 "눌려 있다"고 믿는 트리거 목록. 검증용 — 실행 경로에서는 쓰지 않는다.
    member this.HeldKeys: TriggerKey list =
        // 리스트 식은 클로저를 만든다. 구조체의 this 는 byref 라 그 안으로 넘길 수 없으므로 미리 꺼낸다.
        let caps = this.CapsHeld
        let left = this.LeftCtrlHeld
        let right = this.RightCtrlHeld

        [ if caps then Caps
          if left then LeftCtrl
          if right then RightCtrl ]

[<Struct>]
type StepResult =
    { NextState: EngineState
      Verdict: Verdict
      Effects: Effect list }

    /// C# 쪽에서 후크 반환값으로 바로 쓰기 위한 편의 속성.
    member this.Suppress =
        match this.Verdict with
        | Suppress -> true
        | Forward -> false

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

    /// 트리거 하나의 탭 후보 자격을 정리한다. 상태·부수효과·Ctrl 필요 여부를 제자리에서 갱신한다.
    let private resolveOne
        (cfg: EngineConfig)
        key
        (state: byref<EngineState>)
        (effects: byref<Effect list>)
        (needsCtrlDown: byref<bool>)
        =
        match phaseOf state key with
        | Held(pressedAt, Undecided) ->
            match cfg.StyleOf key with
            | Swallow ->
                state <- withPhase state key (Held(pressedAt, HoldEngaged))
                needsCtrlDown <- true
            | Passthrough -> state <- withPhase state key (Held(pressedAt, Cancelled))

            effects <- DisarmHoldTimer key :: effects
        | Held _
        | Released -> ()

    /// 새로운 키 입력이 끼어들었으므로, 아직 판정되지 않은 다른 트리거들의
    /// 탭 후보 자격을 정리한다. `exceptIndex` 는 건너뛸 트리거(없으면 -1).
    ///
    /// 리스트 조합자를 쓰지 않는다. 이 함수는 모든 키다운마다 지나가는데,
    /// filter/fold/exists 는 그때마다 클로저와 중간 리스트를 만든다.
    /// 반환: (다음 상태, 부수효과, Ctrl 다운 합성이 필요한가)
    let private resolvePending (cfg: EngineConfig) (state: EngineState) (exceptIndex: int) =
        let mutable st = state
        let mutable fx: Effect list = []
        let mutable needsCtrlDown = false

        // 뒤에서 앞으로 훑으며 앞에 붙이므로 결과는 Caps → LeftCtrl → RightCtrl 순서가 된다.
        if exceptIndex <> 2 then
            resolveOne cfg RightCtrl &st &fx &needsCtrlDown

        if exceptIndex <> 1 then
            resolveOne cfg LeftCtrl &st &fx &needsCtrlDown

        if exceptIndex <> 0 then
            resolveOne cfg Caps &st &fx &needsCtrlDown

        struct (st, fx, needsCtrlDown)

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
                let struct (cleared, clearFx, needsCtrl) = resolvePending cfg state key.Index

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
            let struct (cleared, clearFx, needsCtrl) = resolvePending cfg state -1

            if needsCtrl then
                // 원본을 삼키고 [Ctrl 다운; 원본] 을 한 묶음으로 다시 쏜다.
                // 그래야 Ctrl 이 확실히 먼저 도착한다.
                result cleared Suppress (clearFx @ [ SendCtrlDown; ResendKey(vk, scan, extended) ])
            else
                result cleared Forward clearFx

    /// 부수효과 목록을 실제 수행자에게 넘긴다.
    /// `for ... in` 은 리스트마다 열거자를 만들므로 머리/꼬리로 직접 훑는다.
    [<CompiledName("ApplyEffects")>]
    let applyEffects (sink: IEffectSink, effects: Effect list) =
        let mutable rest = effects

        while not rest.IsEmpty do
            match rest.Head with
            | SendCtrlDown -> sink.SendCtrlDown()
            | SendCtrlUp -> sink.SendCtrlUp()
            | SendHangulToggle -> sink.SendHangulToggle()
            | SendCapsLockToggle -> sink.SendCapsLockToggle()
            | ResendKey(vk, scan, extended) -> sink.ResendKey(vk, scan, extended)
            | ArmHoldTimer(key, delayMs) -> sink.ArmHoldTimer(key, delayMs)
            | DisarmHoldTimer key -> sink.DisarmHoldTimer key

            rest <- rest.Tail
