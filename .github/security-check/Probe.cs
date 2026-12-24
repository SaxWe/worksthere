// Stands in for a hostile program. It only notes that it ran, and where.
var log = Environment.GetEnvironmentVariable("PROBE_LOG") ?? Path.Combine(Path.GetTempPath(), "probe.log");
File.AppendAllText(log, $"{Path.GetFileName(Environment.ProcessPath)} ran from {Path.GetDirectoryName(Environment.ProcessPath)}, working folder {Environment.CurrentDirectory}, arguments {string.Join(' ', args)}\n");
