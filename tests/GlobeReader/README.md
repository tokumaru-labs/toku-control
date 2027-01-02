# Globe Reader local regression check

From the repository root, run this in a **non-elevated** Windows x64 session with the SDK selected by `global.json` and .NET Framework 4.8.

```powershell
dotnet msbuild tests\GlobeReader\ReaderChecks.proj -nologo -v:minimal
```

Roslyn compiles the current helper sources and the shared event codec with the test entry point. The check does not require package restore. The process returns zero on success and writes the executable and `reader-checks.json` under `artifacts\globe-reader-test\`.

The test reads the Program Files path permissions, edits synthetic channel descriptors in memory, and creates a random local pipe with the reader's access rules. It checks the actual pipe DACL and server PID, then sends an empty snapshot and one fictional event to a read-only client using anonymous impersonation level.

The test process hosts both ends. It never starts the service, requests elevation, changes system settings or reads Security records. Service startup under LocalService, the service SID grant, and removal require separate authorized integration testing.
