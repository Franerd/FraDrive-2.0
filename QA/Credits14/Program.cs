using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using FraDrive;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        var credits = new SoftwareCredits();
        var label = (TextBlock)credits.Content;
        var links = label.Inlines.OfType<Hyperlink>().ToArray();
        string[] expected = [
            "https://github.com/Franerd/FraDrive-2.0/blob/main/LICENSE",
            "https://github.com/Franerd/FraDrive-2.0/blob/main/SOURCES.md",
            "https://github.com/winfsp/winfsp",
            "https://fradrive.fracommander.uk/privacidade/",
            "https://fradrive.fracommander.uk/termos/"
        ];
        if (!links.Select(x => x.NavigateUri.AbsoluteUri).SequenceEqual(expected)
            || links.Any(x => !x.Focusable || !x.IsEnabled || !System.Windows.Input.KeyboardNavigation.GetIsTabStop(x)))
            throw new InvalidOperationException("Missing or inaccessible link");
        var credit = string.Concat(links[2].Inlines.OfType<Run>().Select(r => r.Text));
        if (credit != "WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos")
            throw new InvalidOperationException("WinFsp notice mismatch");
        foreach (int width in new[] { 225, 260, 320, 420 })
        {
            credits.Measure(new Size(width, double.PositiveInfinity));
            credits.Arrange(new Rect(0, 0, width, credits.DesiredSize.Height));
            credits.UpdateLayout();
            Console.WriteLine($"{width} x {credits.ActualHeight} DIP");
            if (label.ActualWidth > width || label.ActualHeight <= 0
                || label.TextWrapping != TextWrapping.Wrap || label.TextTrimming != TextTrimming.None)
                throw new InvalidOperationException("Unexpected layout");
        }
        Console.WriteLine("PASS WinFsp notice, links, focus and layout");
    }
}
