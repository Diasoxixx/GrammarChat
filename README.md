# Grammar Chat (source code)

A Dalamud plugin for Final Fantasy XIV that fixes the grammar in your chat, drafts replies, and has its own messenger windows. Nothing is sent for you: you always press Enter or Send.

**To install it, or to see everything it does, go to [GrammarChat-Release](https://github.com/Diasoxixx/GrammarChat-Release).** This repo holds the source code; the finished plugin is published there.

## Build it yourself

Install the .NET 10 SDK and XIVLauncher with Dalamud, then run `build.bat` or `dotnet build GrammarChat.csproj -c Release`.

## Publish an update

1. Raise `<Version>` in `GrammarChat.csproj`, the window title in `PluginUi.cs`, and add an entry at the top of `CHANGELOG.md`. Push here.
2. Build: `dotnet build GrammarChat.csproj -c Release -p:Author=Diasoxixx`
3. Run `python3 tools/package.py PATH-TO-GrammarChat-Release`
4. Commit and push GrammarChat-Release. Dalamud then offers the update.
