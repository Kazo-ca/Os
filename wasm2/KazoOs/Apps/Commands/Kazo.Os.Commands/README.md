# Kazo.Os.Commands

The built-in terminal commands of [Kazo OS](https://github.com/Kazo-ca/Os), an operating system
simulation that runs in the browser as a Blazor WebAssembly application: `ls`, `cat`, `grep`,
`curl`, `nano`, `zip`, `ps`, about eighty commands in all. A Kazo OS host references this package once
and loads its single assembly the first time a command runs.

It is not a general-purpose library: the commands only work inside a Kazo OS host.

## What the commands can and cannot reach

Package scanners report that this assembly uses the network, the file system and a shell. Here is
what each of those means in this package.

- **Shell.** The commands run in the Kazo OS terminal, which is itself simulated. The assembly
  starts no process on the machine and calls no native shell. Names such as `/bin/sh` or `bash`
  are paths of the simulated system, printed by `which`.
- **Dynamic code.** Nothing is compiled or evaluated at run time. The `test` command (`[ … ]`)
  parses a conditional expression and computes its result.
- **Files.** Every file access goes through the Kazo OS file API (`KazoFile`, in
  `Kazo.Os.AppSdk`), which serves the simulated file system and applies its permissions.
- **Network.** `curl`, `wget`, `cat` on a URL, `ping`, `nslookup` and `nmap` go through the SDK
  (`KazoHttpClient`, `KazoTcpClient`, `KazoDns`, `KazoPing`). By default they reach the simulated
  network. A real host is reached only through the Kazo OS network relay, when the host offers
  one and the user has approved the `network.real.access` capability for the command.

Each command declares the capabilities it needs in its manifest (`kazoos/manifests/` in this
package), and Kazo OS checks them when the command runs.

## Source and license

Source code: <https://github.com/Kazo-ca/Os>, folder `wasm2/KazoOs/Apps/Commands/Kazo.Os.Commands`.

Licensed under Creative Commons Attribution-NonCommercial 4.0 International (`LICENSE.md` in this
package).
