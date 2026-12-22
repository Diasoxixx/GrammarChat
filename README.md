# Grammar Chat (source, private)

A Dalamud plugin for Final Fantasy XIV that fixes the grammar in your chat, drafts replies, and has its own messenger windows. Nothing is sent for you: you always press Enter or Send.

The finished plugin is published in the public repo [GrammarChat-Release](https://github.com/Marshox/GrammarChat-Release), which Dalamud reads. Never put source code there.

## Publish an update

1. Raise `<Version>` in `GrammarChat.csproj`, the window title in `PluginUi.cs`, and add an entry at the top of `CHANGELOG.md`. Push here.
2. Build: `dotnet build GrammarChat.csproj -c Release -p:Author=Marshox`
3. Run `python3 tools/package.py PATH-TO-GrammarChat-Release`
4. Commit and push GrammarChat-Release. Dalamud then offers the update.
