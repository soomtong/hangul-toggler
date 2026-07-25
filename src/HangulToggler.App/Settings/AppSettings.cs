using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using HangulToggler.App.Input;
using HangulToggler.Core;

namespace HangulToggler.App.Settings;

public sealed class AppSettings
{
    public const int MinThresholdMs = 150;
    public const int MaxThresholdMs = 1000;

    /// <summary>엔진 전체 on/off. 게임 등에서 잠시 끌 때 쓴다.</summary>
    public bool EngineEnabled { get; set; } = true;

    /// <summary>CapsLock: 탭 → 한/영, 홀드 → Ctrl.</summary>
    public bool CapsEnabled { get; set; } = true;

    /// <summary>왼쪽 Ctrl: 탭 → 한/영.</summary>
    public bool LeftCtrlEnabled { get; set; } = true;

    /// <summary>오른쪽 Ctrl: 탭 → 한/영.</summary>
    public bool RightCtrlEnabled { get; set; } = true;

    /// <summary>Shift+CapsLock 으로 진짜 대소문자 잠금을 토글할 수 있게 한다.</summary>
    public bool ShiftCapsTogglesCapsLock { get; set; } = true;

    /// <summary>이 시간 안에 떼면 탭, 넘기면 홀드.</summary>
    public int ThresholdMs { get; set; } = 300;

    public HangulMethod HangulMethod { get; set; } = HangulMethod.VkHangul;

    [JsonIgnore]
    public EngineConfig EngineConfig => new(
        ThresholdMs,
        CapsEnabled,
        LeftCtrlEnabled,
        RightCtrlEnabled,
        ShiftCapsTogglesCapsLock);

    // ---- 저장 / 불러오기 ---------------------------------------------------

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Directory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "HangulToggler");

    public static string FilePath => Path.Combine(Directory, "config.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Normalize();
                    return loaded;
                }
            }
        }
        catch (Exception)
        {
            // 설정이 깨졌으면 조용히 기본값으로 돌아간다. 입력기가 멈추는 것보다 낫다.
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception)
        {
            // 저장 실패가 실행을 막을 이유는 없다.
        }
    }

    private void Normalize()
    {
        ThresholdMs = Math.Clamp(ThresholdMs, MinThresholdMs, MaxThresholdMs);

        if (!Enum.IsDefined(HangulMethod))
        {
            HangulMethod = HangulMethod.VkHangul;
        }
    }
}
