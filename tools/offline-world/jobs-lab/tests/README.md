# Jobs core offline tests

Pure NUnit tests for `Assets/01_Game/00_Framework/Core/Jobs`. The product sources and the EditMode
tests are linked read-only; nothing is copied and no Unity install is needed.

From the worktree root:

```powershell
dotnet test tools/offline-world/jobs-lab/tests/JobsCore.Tests.csproj -c Release
```
