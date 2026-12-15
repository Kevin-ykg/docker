namespace VisionDeployLab;

/// <summary>同一个端口始终对应同一套 Compose 资源和 HTTP 地址。模型文件在各环境间只读共享。</summary>
internal sealed record LabEnvironment
{
    public const int DefaultPort = 8787;
    public int Port { get; }
    public bool IsDefault => Port == DefaultPort;
    public string Project => IsDefault ? "vision-deploy-lab" : $"vision-lab-{Port}";
    public string Image => IsDefault ? "visiondeploylab:1" : $"visiondeploylab:lab-{Port}";
    public Uri Address => new($"http://127.0.0.1:{Port}/");

    public LabEnvironment(int port)
    {
        if (port is < 1024 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), "本机端口应为 1024 到 65535 之间的整数。");
        Port = port;
    }

    // 只有经过验证的端口号参与命名。界面不接受任意命令、远端地址或挂载路径。
    public string Command(string name)
    {
        if (name == "image") return "image ls --filter reference=" + Image + " --format {{.ID}}";
        var command = name switch
        {
            "build" => "build",
            "start" => "up -d --wait --wait-timeout 90",
            "stop" => "stop",
            "down" when !IsDefault => "down",
            "logs" => "logs --tail 50",
            "ps" => "ps",
            "state" => "ps --all --format json inference",
            _ => throw new ArgumentException("该操作不适用于当前环境。", nameof(name))
        };
        return $"compose -p {Project} -f docker/compose.yaml {command}";
    }
}
