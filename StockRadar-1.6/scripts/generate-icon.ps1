# 重新绘制各个 Windows 图标尺寸。较小图标采用更粗的笔画。
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$assets = Join-Path (Split-Path -Parent $PSScriptRoot) 'assets'
[void][IO.Directory]::CreateDirectory($assets)
$output = Join-Path $assets 'StockRadar.ico'
Add-Type -AssemblyName System.Drawing
if (-not ('StockRadarIcon' -as [type])) {
    $references = @([Drawing.Bitmap].Assembly.Location, [Drawing.Color].Assembly.Location)
    if ($PSVersionTable.PSEdition -eq 'Core') {
        $references += Get-ChildItem -LiteralPath $PSHOME -Filter 'System.Private.Windows.*.dll' -File |
            Select-Object -ExpandProperty FullName
    }
    Add-Type -ReferencedAssemblies $references -TypeDefinition @'
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

public static class StockRadarIcon
{
    static GraphicsPath Tile()
    {
        var tile = new GraphicsPath();
        tile.AddArc(2, 2, 112, 112, 180, 90);
        tile.AddArc(142, 2, 112, 112, 270, 90);
        tile.AddArc(142, 142, 112, 112, 0, 90);
        tile.AddArc(2, 142, 112, 112, 90, 90);
        tile.CloseFigure();
        return tile;
    }

    static void Draw(Graphics g, int size)
    {
        bool tiny = size <= 24;
        using (var tile = Tile())
        using (var baseColor = new LinearGradientBrush(new Point(45, 0), new Point(210, 255),
            Color.FromArgb(42, 143, 255), Color.FromArgb(28, 69, 230)))
            g.FillPath(baseColor, tile);

        // 雷达扫过的扇面
        using (var light = new LinearGradientBrush(new Point(98, 34), new Point(167, 105),
            Color.FromArgb(0, 131, 245, 255), Color.FromArgb(200, 131, 245, 255)))
            g.FillPie(light, 40, 40, 176, 176, -109, 65);

        using (var outer = new Pen(Color.White, tiny ? 20f : 15f))
        using (var inner = new Pen(Color.FromArgb(tiny ? 195 : 175, Color.White), tiny ? 13f : 10f))
        using (var sweep = new Pen(Color.White, tiny ? 18f : 14f))
        {
            outer.StartCap = outer.EndCap = LineCap.Round;
            sweep.EndCap = LineCap.Round;
            g.DrawArc(outer, 40, 40, 176, 176, tiny ? -14 : -20, tiny ? 300 : 312);
            g.DrawEllipse(inner, 80, 80, 96, 96);
            g.DrawLine(sweep, 128, 128, 185, 73);
        }
        int r = tiny ? 19 : 16;
        g.FillEllipse(Brushes.White, 128-r, 128-r, r*2, r*2);
        r = tiny ? 25 : 21;
        using (var target = new SolidBrush(Color.FromArgb(77, 255, 201)))
            g.FillEllipse(target, 194-r, 64-r, r*2, r*2);
    }

    static byte[] Frame(int size)
    {
        int canvas = Math.Max(512, size * 4);
        using (var original = new Bitmap(canvas, canvas, PixelFormat.Format32bppPArgb))
        using (var g = Graphics.FromImage(original))
        using (var icon = new Bitmap(size, size, PixelFormat.Format32bppPArgb))
        using (var downsample = Graphics.FromImage(icon))
        using (var bytes = new MemoryStream())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(canvas / 256f, canvas / 256f);
            Draw(g, size);
            downsample.InterpolationMode = InterpolationMode.HighQualityBicubic;
            downsample.PixelOffsetMode = PixelOffsetMode.HighQuality;
            downsample.DrawImage(original, new Rectangle(0, 0, size, size));
            icon.Save(bytes, ImageFormat.Png);
            return bytes.ToArray();
        }
    }

    public static void Write(string destination)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        byte[][] images = Array.ConvertAll(sizes, Frame);
        using (var writer = new BinaryWriter(File.Create(destination)))
        {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; ++i)
            {
                byte dimension = (byte)(sizes[i] % 256);
                writer.Write(dimension);
                writer.Write(dimension);
                writer.Write((ushort)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(images[i].Length);
                writer.Write(offset);
                offset += images[i].Length;
            }
            foreach (byte[] frame in images) writer.Write(frame);
        }
    }
}
'@
}
[StockRadarIcon]::Write($output)
Write-Host "已生成图标 $output"
