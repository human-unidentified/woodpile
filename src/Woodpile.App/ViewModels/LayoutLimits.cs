namespace Woodpile.App.ViewModels;

public static class LayoutLimits
{
    // Fluent's GridSplitter style enforces a 6 px minimum thickness.
    public const double SplitterSize = 6;
    public const double SidebarMinWidth = 180;
    public const double HistoryMinWidth = 500;
    public const double RightHistoryMinWidth = 360;
    public const double RightDetailsMinWidth = 300;
    public const double RightLayoutMinWidth = RightHistoryMinWidth + SplitterSize + RightDetailsMinWidth;
    public const double HistoryMinHeight = 140;
    public const double DetailsMinHeight = 180;
    public const double FilesMinWidth = 220;
    public const double DiffMinWidth = 260;
    public const double RightFilesMinHeight = 120;
    public const double DiffMinHeight = 120;
    public const double ChangesListMinWidth = 280;
    public const double ChangesDiffMinWidth = 280;
    public const double FileHistoryListMinWidth = 220;
    public const double FileHistoryDiffMinWidth = 260;
}
