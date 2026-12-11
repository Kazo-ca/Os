# Local package feed

[ADR 0290](../../../doc/en/wasm/dev/adr/0290-terminal-guest-program-adjustments.md) (answer 333 B):
the Terminal references `Os-x86.Interface`, the contracts of the Os-x86 Feature (ADR 0252 §1).
Os-x86 has not published that package on nuget.org yet, so this folder holds it, built from a named
commit of [Kazo-ca/Os-x86](https://github.com/Kazo-ca/Os-x86). `../nuget.config` adds the folder as a
package source.

| Package | Version | Os-x86 commit |
|---|---|---|
| `Os-x86.Interface` | `0.1.0-alpha.e4b774d` | `e4b774d30b5da03ed7d8e2cbc180fb0c158118b5` (`j0/base`) |

Rebuild it from a clean copy of that commit (the repository's `Directory.Build.*` files only bring the
Kazo OS submodule, which this project does not use):

```sh
git archive <commit> src/OsX86.Interface global.json | tar -x -C <empty folder>
cd <empty folder>
echo '<Project></Project>' > Directory.Build.props
echo '<Project></Project>' > Directory.Build.targets
dotnet pack src/OsX86.Interface/OsX86.Interface.csproj -c Release -p:Version=0.1.0-alpha.<short commit> -p:ContinuousIntegrationBuild=true
```

The Terminal does not depend on this package in the NuGet sense: it references `OsX86.Interface.dll`
directly and embeds it in its own package (`lib/net10.0`), so a host that takes `Kazo.Os.Apps.Terminal`
needs nothing else. When Os-x86 publishes the package on nuget.org, the Terminal takes the file from
there and this folder is removed.
