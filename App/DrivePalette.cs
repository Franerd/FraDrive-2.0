using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FraDrive;

internal static class DrivePalette
{
    internal static void Apply(Border card, TextBlock letter, TextBlock percent, ProgressBar meter, TextBlock category, string type)
    {
        var hue=(Color)ColorConverter.ConvertFromString(type switch
        {
            "drive" => "#44E1FA",
            "mega" => "#FF8194",
            "onedrive" => "#70ACFF",
            "terabox" => "#B19AFF",
            "webdav" => "#45E3BF",
            "s3" => "#FFBC6B",
            _ => "#9EC3FF"
        });
        Color Tone(double mix) => Color.FromRgb((byte)(16+(hue.R-16)*mix),
            (byte)(24+(hue.G-24)*mix),(byte)(44+(hue.B-44)*mix));
        LinearGradientBrush Gradient(double start,double end)
        {
            var brush=new LinearGradientBrush(Tone(start),Tone(end),new Point(0,0),new Point(.97,.8));
            brush.GradientStops.Add(new GradientStop(Tone((start+end)*.32),.46));
            brush.Freeze();
            return brush;
        }
        var ink=new SolidColorBrush(hue);
        ink.Freeze();
        card.Background=Gradient(.17,.012);
        card.Style = new Style(typeof(Border),card.Style)
        {
            Setters = {new Setter(Border.BorderBrushProperty, Gradient(.52,.14))}
        };
        letter.Foreground=percent.Foreground=ink;
        meter.Foreground=new LinearGradientBrush(Tone(.73), hue,0);
        if (letter.Parent is StackPanel {Parent: Border tile} labels)
        {
            tile.Background=Gradient(.36,.08);
            tile.BorderBrush=Gradient(.84,.36);
            if(labels.Children.Count>1 && labels.Children[1] is TextBlock tag) tag.Foreground=ink;
        }
        if (category.Parent is Border badge)
        {
            badge.Background=new SolidColorBrush(Tone(.15));
            category.Foreground=ink;
        }
    }
}
