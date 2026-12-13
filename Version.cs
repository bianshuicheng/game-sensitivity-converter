using System.Reflection;

[assembly: AssemblyTitle("鼠标灵敏度转换 · " + Converter.Release)]
[assembly: AssemblyProduct("鼠标灵敏度转换")]
[assembly: AssemblyDescription("游戏灵敏度实测、换算和记录管理")]
[assembly: AssemblyVersion(Converter.Release + ".0.0")]
[assembly: AssemblyFileVersion(Converter.Release + ".0.0")]
[assembly: AssemblyInformationalVersion(Converter.Release)]

public sealed partial class Converter
{
    internal const string Release = "0.7";
}
