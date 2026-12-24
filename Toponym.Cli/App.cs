global using static Toponym.Cli.App;

namespace Toponym.Cli;

using OsmDataKit;
using OsmDataKit.Logging;

public static class App
{
    public static OsmConsoleLogger Logger { get; } = new();

    public static OsmLoader Loader { get; } = new(Constants.OsmCacheDir, Logger);
}
