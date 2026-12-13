var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();

// No background services yet: GTFS import (phase 2) and GTFS-Realtime polling (phase 5) will be registered here.

builder.Build().Run();
