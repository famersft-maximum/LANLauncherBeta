using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace LANLauncher;

public enum PadButton
{
    Up, Down, Left, Right,
    A, B, X, Y,
    Start, Back,
    LB, RB, LT, RT,
    Guide
}

/// <summary>
/// Опрос геймпада через XInput (Xbox и совместимые). События приходят в потоке интерфейса.
/// Для направлений работает автоповтор — можно удерживать стик или крестовину.
/// </summary>
public sealed class GamepadPoller
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static extern uint GetState14(uint index, out XInputState state);

    // Недокументированная функция №100: единственный способ увидеть кнопку Xbox (Guide)
    [DllImport("xinput1_4.dll", EntryPoint = "#100")]
    private static extern uint GetStateEx14(uint index, out XInputState state);

    [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
    private static extern uint GetState13(uint index, out XInputState state);

    private const ushort DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008;
    private const ushort GuideMask = 0x0400;
    private const ushort StartMask = 0x0010, BackMask = 0x0020, LbMask = 0x0100, RbMask = 0x0200;
    private const ushort AMask = 0x1000, BMask = 0x2000, XMask = 0x4000, YMask = 0x8000;
    private const int StickThreshold = 16000;
    private const int TriggerThreshold = 140;

    private static readonly int ButtonCount = Enum.GetValues<PadButton>().Length;

    private readonly DispatcherTimer _timer;
    private readonly bool[] _down;
    private readonly bool[] _now;
    private readonly DateTime[] _nextRepeat;

    private int _controller = -1;
    private DateTime _nextConnectCheck = DateTime.MinValue;
    private bool _useLegacyDll;
    private bool _unavailable;
    private bool _exUnavailable;

    public bool IsConnected { get; private set; }

    /// <summary>Кнопка нажата (для направлений — ещё и при удержании).</summary>
    public event Action<PadButton>? Pressed;

    /// <summary>Геймпад подключили или отключили.</summary>
    public event Action<bool>? ConnectionChanged;

    public GamepadPoller()
    {
        _down = new bool[ButtonCount];
        _now = new bool[ButtonCount];
        _nextRepeat = new DateTime[ButtonCount];
        _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += (_, _) => Poll();
    }

    public void Start() => _timer.Start();

    public void Stop() => _timer.Stop();

    /// <summary>Кнопка сейчас зажата.</summary>
    public bool IsDown(PadButton button) => _down[(int)button];

    private uint Read(int index, out XInputState state)
    {
        try
        {
            if (!_exUnavailable && !_useLegacyDll)
            {
                try
                {
                    return GetStateEx14((uint)index, out state);
                }
                catch (EntryPointNotFoundException)
                {
                    _exUnavailable = true;
                }
            }
            return _useLegacyDll ? GetState13((uint)index, out state) : GetState14((uint)index, out state);
        }
        catch (DllNotFoundException)
        {
            if (!_useLegacyDll)
            {
                _useLegacyDll = true;
                return Read(index, out state);
            }
            _unavailable = true;
            state = default;
            return 1;
        }
        catch (EntryPointNotFoundException)
        {
            _unavailable = true;
            state = default;
            return 1;
        }
    }

    private bool TryGetState(out XInputState state)
    {
        state = default;
        if (_unavailable) return false;

        if (_controller >= 0)
        {
            if (Read(_controller, out state) == 0) return true;
            _controller = -1; // потеряли геймпад
        }

        // Опрашивать отключённые слоты каждый кадр накладно — ищем раз в секунду
        if (DateTime.UtcNow < _nextConnectCheck) return false;
        _nextConnectCheck = DateTime.UtcNow.AddSeconds(1);

        for (var i = 0; i < 4; i++)
        {
            if (Read(i, out state) == 0)
            {
                _controller = i;
                return true;
            }
        }
        return false;
    }

    private static bool IsDirection(int button) => button <= (int)PadButton.Right;

    private void Poll()
    {
        if (!TryGetState(out var state))
        {
            if (IsConnected)
            {
                IsConnected = false;
                Array.Clear(_down);
                ConnectionChanged?.Invoke(false);
            }
            return;
        }

        if (!IsConnected)
        {
            IsConnected = true;
            ConnectionChanged?.Invoke(true);
        }

        var pad = state.Gamepad;
        Array.Clear(_now);
        _now[(int)PadButton.Up] = (pad.Buttons & DpadUp) != 0 || pad.ThumbLY > StickThreshold;
        _now[(int)PadButton.Down] = (pad.Buttons & DpadDown) != 0 || pad.ThumbLY < -StickThreshold;
        _now[(int)PadButton.Left] = (pad.Buttons & DpadLeft) != 0 || pad.ThumbLX < -StickThreshold;
        _now[(int)PadButton.Right] = (pad.Buttons & DpadRight) != 0 || pad.ThumbLX > StickThreshold;
        _now[(int)PadButton.A] = (pad.Buttons & AMask) != 0;
        _now[(int)PadButton.B] = (pad.Buttons & BMask) != 0;
        _now[(int)PadButton.X] = (pad.Buttons & XMask) != 0;
        _now[(int)PadButton.Y] = (pad.Buttons & YMask) != 0;
        _now[(int)PadButton.Guide] = (pad.Buttons & GuideMask) != 0;
        _now[(int)PadButton.Start] = (pad.Buttons & StartMask) != 0;
        _now[(int)PadButton.Back] = (pad.Buttons & BackMask) != 0;
        _now[(int)PadButton.LB] = (pad.Buttons & LbMask) != 0;
        _now[(int)PadButton.RB] = (pad.Buttons & RbMask) != 0;
        _now[(int)PadButton.LT] = pad.LeftTrigger > TriggerThreshold;
        _now[(int)PadButton.RT] = pad.RightTrigger > TriggerThreshold;

        var time = DateTime.UtcNow;
        for (var i = 0; i < ButtonCount; i++)
        {
            if (_now[i])
            {
                if (!_down[i])
                {
                    _down[i] = true;
                    if (IsDirection(i)) _nextRepeat[i] = time.AddMilliseconds(380);
                    Pressed?.Invoke((PadButton)i);
                }
                else if (IsDirection(i) && time >= _nextRepeat[i])
                {
                    _nextRepeat[i] = time.AddMilliseconds(110);
                    Pressed?.Invoke((PadButton)i);
                }
            }
            else
            {
                _down[i] = false;
            }
        }
    }
}
