using System;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Huajing
{
    // 仅生成可手动导入的配色，不写入 Codex，也不自动更改账户颜色。
    internal static class Palette
    {
        // 每行依次为深色背景、文字、强调色和浅色背景、文字、强调色。
        private static readonly string[,] Colors =
        {
            { "#102D33", "#F0F9F8", "#76DCD2", "#F2F8F6", "#153337", "#006E70" }, // 杏花
            { "#22262B", "#F2F2ED", "#C6CFDB", "#F7F5EF", "#252830", "#475D73" }, // 水墨
            { "#171A34", "#F2F1FF", "#B6B2FF", "#F4F4FC", "#222445", "#5444AE" }, // 星云
            { "#102D29", "#F2F8F0", "#7DDCAC", "#EFF7F0", "#17362E", "#196749" }, // 青绿
            { "#202329", "#F5F6FA", "#9CCAFF", "#F6F8FA", "#222A35", "#305E95" }, // 自选图片
            // 梵高作品的可选配色。分别取自蓝天、星月、麦穗、花瓣和河面倒影的颜色。
            { "#103138", "#F4FBF9", "#98E5DE", "#F0FAFA", "#16373E", "#086777" },
            { "#12203C", "#FAF9F0", "#F2CF61", "#F2F5FC", "#17284A", "#2752A3" },
            { "#242B20", "#FAF8EE", "#F2D376", "#FAF8EE", "#303823", "#51672B" },
            { "#282637", "#FCF8FF", "#C9BCFF", "#F7F6FC", "#2B2844", "#5B488A" },
            { "#0F2534", "#F5F9F8", "#E9CD84", "#F1F7F8", "#143445", "#14627C" },
            // 雪山系列。原生配色仍需用户主动选择导入，分层主题不会写入这些设置。
            { "#101B31", "#F7FAFF", "#A6EBD8", "#F4F8FC", "#132537", "#096B60" },
            { "#142438", "#FBFCFF", "#A3CDEE", "#F8FAFF", "#132238", "#2B557F" },
            { "#0A2632", "#F6FDFE", "#7BE1EA", "#F1FBFC", "#09262B", "#076774" },
            { "#231F30", "#FFF8F6", "#FFB28B", "#FFF8F3", "#322131", "#8C4029" }
        };

        // 按桌面端 v1 分享格式生成单个模式的主题，所有字符串均来自固定选项。
        public static string Theme(int index, bool dark, bool scholarly)
        {
            if (index < 0 || index >= Colors.GetLength(0)) index = 4;
            int column = dark ? 0 : 3;
            string variant = dark ? "dark" : "light";
            string content = scholarly ? "\"Times New Roman, SimSun, serif\"" : "null";

            // 采用内置语义色，让增删内容和技能标识保持可辨识。
            string semantic = dark
                ? "{\"diffAdded\":\"#40C977\",\"diffRemoved\":\"#FA423E\",\"skill\":\"#AD7BF9\"}"
                : "{\"diffAdded\":\"#00A240\",\"diffRemoved\":\"#BA2623\",\"skill\":\"#924FF7\"}";

            // 代码字体和界面字体使用默认值，学术字体只作用于聊天和页面正文。
            return "codex-theme-v1:{\"codeThemeId\":\"codex\",\"variant\":\"" + variant +
                "\",\"theme\":{\"surface\":\"" + Colors[index, column] +
                "\",\"ink\":\"" + Colors[index, column + 1] +
                "\",\"accent\":\"" + Colors[index, column + 2] +
                "\",\"accentSource\":\"custom\",\"contrast\":" + (dark ? "60" : "45") +
                ",\"opaqueWindows\":false,\"fonts\":{\"ui\":null,\"code\":null,\"content\":" +
                content + "},\"semanticColors\":" + semantic + "}}";
        }

        // 按行筛选桌面外观模式，不保存、记录或解析其他配置项。
        public static bool IsDark()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                           ".codex", "config.toml");
                bool desktop = false;
                foreach (string line in File.ReadLines(path))
                {
                    // 离开 [desktop] 节时立即停止，避免读取其余配置。
                    if (line.TrimStart().StartsWith("[", StringComparison.Ordinal))
                    {
                        if (desktop) break;
                        desktop = Regex.IsMatch(line, @"^\s*\[\s*desktop\s*\]\s*(?:#.*)?$");
                        continue;
                    }
                    if (!desktop) continue;

                    // 兼容单引号、双引号和行尾注释。跟随系统时使用下方的系统设置。
                    Match mode = Regex.Match(line,
                        @"^\s*(?:appearanceTheme|""appearanceTheme""|'appearanceTheme')\s*=\s*(['""])(dark|light|system)\1\s*(?:#.*)?$");
                    if (!mode.Success) continue;
                    if (mode.Groups[2].Value != "system") return mode.Groups[2].Value == "dark";
                    break;
                }
            }
            // 文件缺失、临时锁定或无权限时，仍可使用 Windows 的应用外观。
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }

            // 注册表仅以只读方式打开。无该项时采用 Windows 默认浅色。
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    return key != null && object.Equals(key.GetValue("AppsUseLightTheme"), 0);
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.Security.SecurityException) { return false; }
        }
    }
}
