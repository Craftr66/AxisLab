using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Script.Methods;

// AxisLab 2.2 · VisionMaster 4.3 流程「脚本」模块模板（逻辑工具 -> 脚本）
//
// 输入变量配置（在脚本模块左侧添加并绑定）：
//   isOk    (int)   -> 绑定「标定转换」的 模块状态（1=OK，0=NG）
//   robotX  (float) -> 绑定「标定转换」的 转换坐标X（mm）
//   robotY  (float) -> 绑定「标定转换」的 转换坐标Y（mm）
//   robotRz (float) -> 绑定「标定转换」的 转换角度（deg，不绑默认 0）
//
// 输出变量配置（在脚本模块左侧添加）：
//   sendStatus (string) -> 显示回传状态或 AxisLab 返回的报错信息

public partial class UserScript : ScriptMethods, IProcessMethods
{
    // 留空 = 自动从本机 desktop.log 读取当前 AxisLab HTTP 地址（推荐，重启免改端口）
    // 跨电脑联调时可手填，例如："http://192.168.1.20:53120"
    private const string ManualAxisLabUrl = "";

    // 设为 false 以启用角度纠偏（抓起时按工件角度旋转手腕，码垛放下时自动摆正为 0°）
    private static readonly bool LockAngleZero = false;

    // 角度方向系数：默认 1f；如果发现放下后工件更歪了（角度翻倍），请改为 -1f
    private static readonly float AngleSign = 1f;

    // 可选：启用工艺角度筛选（> 0 时，绝对角度超过此阈值的工件判 NG 走排废分支；0 表示不筛选）
    private static readonly float MaxAllowedAbsAngleDeg = 0f;

    public void Init()
    {
    }

    public bool Process()
    {
        try
        {
            int isOk = 0;
            float robotX = 0f;
            float robotY = 0f;
            float robotRz = 0f;

            GetIntValue("isOk", ref isOk);
            GetFloatValue("robotX", ref robotX);
            GetFloatValue("robotY", ref robotY);
            GetFloatValue("robotRz", ref robotRz);

            bool ok = isOk == 1;
            robotRz = LockAngleZero ? 0f : robotRz * AngleSign;
            if (ok && MaxAllowedAbsAngleDeg > 0f && Math.Abs(robotRz) > MaxAllowedAbsAngleDeg)
            {
                ok = false;
            }

            string baseUrl = ResolveAxisLabUrl();
            if (string.IsNullOrEmpty(baseUrl))
            {
                SetStringValue("sendStatus", "未找到 AxisLab 地址，请先启动 AxisLab-Simulator.exe");
                return true;
            }

            // 等待 AxisLab 进入 WaitVision 状态（最多等 2 秒，避免 VM 算太快早于步骤切换）
            uint requestId = 0;
            long triggerSeq = 0;
            string waitStatus = "";
            for (int attempt = 0; attempt < 40; attempt++)
            {
                string resp = HttpGet(baseUrl + "/api/v1/cell/vision-request");
                waitStatus = ExtractString(resp, "status");
                requestId = ExtractUInt(resp, "requestId");
                triggerSeq = ExtractLong(resp, "triggerSequence");
                if (waitStatus == "Waiting" && requestId > 0) break;
                Thread.Sleep(50);
            }

            if (waitStatus != "Waiting" || requestId == 0)
            {
                SetStringValue("sendStatus", "AxisLab 当前未在等待视觉结果（status=" + waitStatus + "）");
                return true;
            }

            string payload = string.Format(
                CultureInfo.InvariantCulture,
                "{{\"requestId\":{0},\"triggerSequence\":{1},\"ok\":{2},\"x\":{3:F3},\"y\":{4:F3},\"rz\":{5:F3},\"frame\":\"base\"}}",
                requestId,
                triggerSeq,
                ok ? "true" : "false",
                ok ? robotX : 0f,
                ok ? robotY : 0f,
                ok ? robotRz : 0f);

            HttpPostJson(baseUrl + "/api/v1/cell/vision-result", payload);
            SetStringValue("sendStatus", string.Format(
                CultureInfo.InvariantCulture,
                "发送成功 req=#{0} trig=#{1} {2} ({3:F2}, {4:F2}, {5:F2}deg)",
                requestId, triggerSeq, ok ? "OK" : "NG", robotX, robotY, robotRz));
        }
        catch (WebException ex)
        {
            string detail = ex.Message;
            if (ex.Response != null)
            {
                try
                {
                    using (var reader = new StreamReader(ex.Response.GetResponseStream(), Encoding.UTF8))
                    {
                        detail = reader.ReadToEnd();
                    }
                }
                catch { }
            }
            SetStringValue("sendStatus", "AxisLab 拒收/通信异常: " + detail);
        }
        catch (Exception ex)
        {
            SetStringValue("sendStatus", "脚本异常: " + ex.Message);
        }
        return true;
    }

    private static string ResolveAxisLabUrl()
    {
        if (!string.IsNullOrWhiteSpace(ManualAxisLabUrl))
            return ManualAxisLabUrl.TrimEnd('/');

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] logs = new[]
        {
            Path.Combine(localAppData, "AxisLabSuite", "Simulator-2.1", "desktop.log"),
            Path.Combine(localAppData, "AxisLab", "desktop.log")
        };

        string bestUrl = null;
        DateTime bestTime = DateTime.MinValue;
        var pattern = new Regex(@"ServiceReady\s+(http://\S+)", RegexOptions.IgnoreCase);

        foreach (string path in logs)
        {
            if (!File.Exists(path)) continue;
            DateTime mtime = File.GetLastWriteTimeUtc(path);
            if (mtime < bestTime) continue;

            string last = null;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs, Encoding.UTF8))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.IndexOf("ServiceReady", StringComparison.OrdinalIgnoreCase) >= 0)
                        last = line;
                }
            }
            if (last == null) continue;
            Match m = pattern.Match(last);
            if (m.Success)
            {
                bestTime = mtime;
                bestUrl = m.Groups[1].Value.TrimEnd('/');
            }
        }
        return bestUrl;
    }

    private static string HttpGet(string url)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "GET";
        req.Timeout = 3000;
        req.Proxy = null;
        using (var resp = (HttpWebResponse)req.GetResponse())
        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            return sr.ReadToEnd();
    }

    private static string HttpPostJson(string url, string json)
    {
        byte[] data = Encoding.UTF8.GetBytes(json);
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "POST";
        req.ContentType = "application/json; charset=utf-8";
        req.ContentLength = data.Length;
        req.Timeout = 3000;
        req.Proxy = null;
        using (var stream = req.GetRequestStream())
            stream.Write(data, 0, data.Length);
        using (var resp = (HttpWebResponse)req.GetResponse())
        using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            return sr.ReadToEnd();
    }

    private static string ExtractString(string json, string key)
    {
        Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
        return m.Success ? m.Groups[1].Value : "";
    }

    private static uint ExtractUInt(string json, string key)
    {
        Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*(\\d+)");
        uint val;
        return m.Success && uint.TryParse(m.Groups[1].Value, out val) ? val : 0u;
    }

    private static long ExtractLong(string json, string key)
    {
        Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*(\\d+)");
        long val;
        return m.Success && long.TryParse(m.Groups[1].Value, out val) ? val : 0L;
    }
}
