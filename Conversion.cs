using System;
using System.Globalization;

internal sealed class ConversionResult
{
    public decimal Sensitivity { get; private set; }
    public decimal CmPerTurn { get; private set; }
    public string Formula { get; private set; }

    public ConversionResult(decimal sensitivity, decimal cmPerTurn, string formula)
    {
        Sensitivity = sensitivity;
        CmPerTurn = cmPerTurn;
        Formula = formula;
    }
}

internal static class Conversion
{
    public static string Format(decimal value)
    {
        if (value == 0)
            return "0";
        // Preserve ten significant digits below 1, where a fixed number of decimal places
        // can lose most of the precision. Keep every integer digit when values are large.
        int magnitude = (int)Math.Floor(Math.Log10(Math.Abs((double)value)));
        int places = Math.Max(0, Math.Min(28, 9 - magnitude));
        decimal rounded = decimal.Round(value, places);
        return rounded.ToString("0.############################", CultureInfo.InvariantCulture);
    }

    public static ConversionResult Calculate(GameProfile source, GameProfile target,
        decimal sourceSensitivity, int sourceDpi, int targetDpi)
    {
        if (source == null || target == null || source.Counts <= 0 || target.Counts <= 0 ||
            source.Sensitivity <= 0 || target.Sensitivity <= 0)
            throw new ArgumentException("请先在两个游戏中各完成一圈测量，并填写测量时的灵敏度。");
        if (sourceSensitivity <= 0 || sourceDpi <= 0 || targetDpi <= 0)
            throw new ArgumentException("使用中的灵敏度和两边的 DPI 都必须大于零。");

        // At a fixed look mode, counts per revolution times sensitivity is a game constant.
        // Synthetic relative counts bypass physical DPI during calibration.
        try
        {
            decimal sourceConstant = source.Counts * source.Sensitivity;
            decimal targetConstant = target.Counts * target.Sensitivity;
            decimal playedCounts = sourceConstant / sourceSensitivity;
            if (playedCounts == 0)
                throw new OverflowException();
            decimal output = targetConstant / playedCounts * sourceDpi / targetDpi;
            decimal cm = playedCounts / sourceDpi * 2.54m;
            if (output <= 0 || cm <= 0)
                throw new OverflowException();

            string formula = string.Format(CultureInfo.InvariantCulture,
                "目标灵敏度 = 原使用灵敏度 × (目标圈计数 × 目标实测灵敏度) ÷ (原圈计数 × 原实测灵敏度) × 原使用 DPI ÷ 目标使用 DPI\r\n" +
                "= {0} × ({1} × {2}) ÷ ({3} × {4}) × {5} ÷ {6} ≈ {7}",
                Format(sourceSensitivity), target.Counts, Format(target.Sensitivity), source.Counts,
                Format(source.Sensitivity), sourceDpi, targetDpi, Format(output));
            return new ConversionResult(output, cm, formula);
        }
        catch (OverflowException)
        {
            throw new ArgumentException("输入值超出计算范围，请检查灵敏度、圈计数和 DPI。");
        }
    }
}
