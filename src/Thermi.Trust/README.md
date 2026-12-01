# Thermi.Trust

What thermi checks with Windows before it runs or changes anything as SYSTEM, or installs anything. The overlay's elevated mode installs the driver only from such a folder once its installer's signature holds, and the service takes an update only when thermi's certificate signed its catalog (`docs/adr/0008-updates.md`). It depends on nothing of thermi's, and on no package but logging's interfaces and the event log's, for the event log both Windows hosts write to (`docs/adr/0028-the-services-log-to-files-and-keep-their-crashes.md`).

- `AdminFolder.cs`: a folder only administrators, SYSTEM and Windows' installer may change, or that only they read too, made that way from its first moment.
- `EventLogger.cs`: the Application event log, as an `ILogger`.
- `Authenticode.cs`: whether Windows holds a file's signature valid, and from whom.
- `FileCatalog.cs`: whether a release's `thermi.cat` lists every file of its version with its own hash.
- `LockFile.cs`: whether an update's `switch.lock` is held by a running process, not left behind by a power cut.
