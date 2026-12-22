# Grammar Chat

A Dalamud plugin for Final Fantasy XIV that fixes the grammar in your chat, drafts replies, and has its own messenger windows. Nothing is sent for you: you always press Enter or Send.

## Install

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add this link, press **+**, then save:
   `https://github.com/Marshox/GrammarChat/releases/latest/download/repo.json`
3. Type `/xlplugins`, search for **Grammar Chat** and install it.

## Publish an update

1. Change the code, raise `<Version>` in `GrammarChat.csproj`, and add an entry at the top of `CHANGELOG.md`.
2. Push to `main`. GitHub builds it and publishes the release, and Dalamud offers the update.

If the version was not raised, the build is only checked and nothing is published.
