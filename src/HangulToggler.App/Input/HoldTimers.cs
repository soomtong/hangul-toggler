using System;
using System.Threading;
using HangulToggler.Core;

namespace HangulToggler.App.Input;

/// <summary>
/// 홀드 판정 타이머 세 개(Caps · 왼쪽 Ctrl · 오른쪽 Ctrl).
///
/// System.Threading.Timer 는 콜백을 스레드풀에 올린다. 다른 코드가 풀을 붐비게 만들면
/// 홀드 판정이 통째로 밀리고, 그동안 Caps 를 누르고 있어도 Ctrl 이 내려가지 않는다.
/// 지연이 곧 체감 품질이라 우선순위를 올린 전용 스레드 하나가 마감 시각을 지킨다.
///
/// 무장/해제는 long 하나를 쓰고 이벤트를 깨우는 게 전부라, 후크 스레드가 락 안에서
/// 불러도 막히지 않는다.
/// </summary>
internal sealed class HoldTimers : IDisposable
{
    private const long Never = long.MaxValue;

    private static readonly TriggerKey[] Keys = { TriggerKey.Caps, TriggerKey.LeftCtrl, TriggerKey.RightCtrl };

    private readonly Action<TriggerKey> _onElapsed;
    private readonly AutoResetEvent _wake = new(initialState: false);
    private readonly long[] _deadlines = { Never, Never, Never };
    private readonly Thread _thread;

    private volatile bool _running = true;

    public HoldTimers(Action<TriggerKey> onElapsed)
    {
        _onElapsed = onElapsed;

        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal,
            Name = "HangulToggler.HoldTimer",
        };

        _thread.Start();
    }

    public void Arm(TriggerKey key, int delayMs)
    {
        Volatile.Write(ref _deadlines[key.Index], Environment.TickCount64 + delayMs);
        _wake.Set();
    }

    /// <summary>해제는 깨울 필요가 없다. 타이머 스레드는 다음에 일어날 때 알아서 넘긴다.</summary>
    public void Disarm(TriggerKey key) => Volatile.Write(ref _deadlines[key.Index], Never);

    private void Loop()
    {
        while (_running)
        {
            var now = Environment.TickCount64;
            var next = Never;
            var fired = false;

            for (var i = 0; i < _deadlines.Length; i++)
            {
                var due = Volatile.Read(ref _deadlines[i]);
                if (due == Never) continue;

                if (due > now)
                {
                    if (due < next) next = due;
                    continue;
                }

                // 읽은 뒤에 해제되거나 다시 무장됐다면 울리지 않는다.
                if (Interlocked.CompareExchange(ref _deadlines[i], Never, due) == due)
                {
                    _onElapsed(Keys[i]);
                    fired = true;
                }
            }

            // 울린 김에 나머지 마감 시각을 다시 계산한다.
            if (fired) continue;

            var wait = next == Never
                ? Timeout.Infinite
                : (int)Math.Clamp(next - Environment.TickCount64, 0, int.MaxValue);

            _wake.WaitOne(wait);
        }
    }

    public void Dispose()
    {
        _running = false;
        _wake.Set();

        // 빠져나온 걸 확인한 뒤에만 이벤트를 버린다.
        // 아직 WaitOne 안에 있는데 Dispose 하면 그 스레드에서 예외가 난다.
        if (_thread.Join(millisecondsTimeout: 1000))
        {
            _wake.Dispose();
        }
    }
}
