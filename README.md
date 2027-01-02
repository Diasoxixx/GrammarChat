<p align="center"><img src="images/icon.png" width="140" alt="Grammar Chat icon"></p>

# Grammar Chat

A Dalamud plugin for Final Fantasy XIV that fixes the grammar in your messages, helps you write replies, and gives you instant-messenger windows for tells and chat channels.

**It never sends a message for you.** You always press Enter or Send yourself.

## Install

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add this link, press **+**, then save:

   ```
   https://github.com/Diasoxixx/GrammarChat/releases/latest/download/repo.json
   ```
3. Type `/xlplugins`, search for **Grammar Chat** and install it.

## Quick start

1. Type `/grammar` to open the settings.
2. In the **Connection** tab, pick an AI service, paste your own API key and press **Test the connection**. No key? Turn off **Use AI** to use LanguageTool instead.
3. Type a message in the chat bar and press **Ctrl+G**.
4. Click a suggestion, or press **Ctrl+1** to **Ctrl+5**. Then send it yourself.

## What it does

### Grammar check
- Gives you 1 to 5 corrected versions of what you typed.
- **Works in most text boxes:** the chat bar, the messenger windows, other plugins' text boxes, and the game's own boxes such as Party Finder comments, mail and search info.
- **Review changes** compares your text with a suggestion word by word, so you can take only the changes you want. Point at a change to see why, when there is a simple rule for it.
- **Keeps game words as they are:** slang like *mit*, *LB3* and *o7*, names from the game, the people you chat with, and your own word list.
- Writing styles you can switch between, and prompts you can edit.
- Optional checking while you type, first-letter capitals and offline autocorrect.

### Reply help
- **Ctrl+R** drafts an answer to your latest tell or party message.
- Right-click a player to reply to that person.
- Tell it how to answer (agree, say no politely, and so on) before it writes.
- **Other plugins:** copy a message, press **Ctrl+R** in the plugin's text box, and click the draft to put it in. In **AetherLove** it can read the open chat by itself. Off until you turn it on in the Replies tab. A **Reply** button shows beside the window while you type in an AetherLove chat, or in a chat box you marked.
- **Sounds like me:** learns your style from your own past messages.
- **Game-aware replies:** can mention your job, where you are, or that you're in a duty.

### Today page
- Shows who is waiting for your answer, which of your questions nobody answered, and who you talked to today.
- Reads the chat logs on your PC, without the AI. Also `/gim today`.

### What's new
- Lists the latest features, each with its switch. The window starts there once after an update.

### Backup
- Keeps your settings, notes and reminders in one file, and puts them back. API keys and chat logs are left out.

### Self-test
- A page that shows what works in your game, with a report to copy that has no names, messages or keys.

### Find a setting
- A search box in the menu finds any setting and takes you to it.

### Tone check
- Warns when a message may sound harsh, with a second Enter to send it anyway. Off until you turn it on.

### Say hello again
- Shows friends you haven't talked to for a while on the Today page, with a line to start from that you change and send yourself.

### Reminders
- Finds plans with a day and time in your chats and offers to remind you, on the Today page. Or right-click a message, or type your own.

### My mistakes
- What you get wrong most, counted from the suggestions you take. Kept on your PC, no AI credit.

### Catch me up
- A short AI summary of what you missed in a messenger window, with what needs you first.
- Off until you turn it on in the Smart tab, and only asked for when you press it.

### Person card
- Your note on someone, when you last talked and what about, and the topics that come up a lot.
- Click a name on the Today page, or right-click someone in the game, the history browser or their messenger window.

### Wrong chat warning
- Tells you when a message looks meant for someone else, such as an answer to a tell typed in Free Company chat.
- A messenger window waits for a second Enter, or moves the text to the right person. The chat bar shows a note above it.
- Works without the AI, and nothing leaves your PC. Turn it off in the **Smart** tab.

### Messenger windows
- Separate windows or tabs for tells, party, say, Free Company, linkshells and more.
- A **Party** button in each tell window swaps it to party chat and back, in the same place.
- A message box that wraps long text, with grammar check and reply drafts built in.
- Quick phrases that fill in the name, place, job or time: "Hi {name}, I'm in {place}".
- A private note for each contact, such as "raid lead, Tuesdays".

### Chat history
- Keeps a chat log for each person, saved on your PC.
- Search every log by word, person or date.
- **Ask the AI** a question like "what time did they say raid was?" and see the lines the answer came from.

### Voice typing
- Hold **Alt+V**, speak and let go. Your words are typed where your cursor is.
- Uses Groq, OpenAI or your own Whisper server.

### Friend memory
- Notes what matters to your friends, like an exam on Friday or a job they're levelling, and reminds you to ask about it when they message you.

### Extras
- Change any shortcut in the **Keys** tab.
- See how many tokens you've used, and the cost when you use OpenRouter.
- Change the colours in the **Look** tab.

## Commands

| Command | What it does |
|---|---|
| `/grammar` | Opens the settings |
| `/grammar <text>` | Checks that text |
| `/grammar style <name>` | Switches writing style |
| `/grammar replystyle <name>` | Switches reply style |
| `/gim Name Surname@World` | Opens a messenger window for that player |
| `/gim party` (or `say`, `fc`, `ls1`...) | Opens a messenger window for that channel |
| `/gim today` | Shows who is waiting for your answer |

## Default shortcuts

| Keys | What they do |
|---|---|
| Ctrl+G | Check grammar |
| Ctrl+1 to Ctrl+5 | Use a suggestion |
| Ctrl+R | Draft a reply |
| Alt+V (hold) | Voice typing, once turned on |

## AI services

You use your own account and key, and the service may charge you.

- **Online:** OpenRouter, OpenAI, Anthropic, Google Gemini, DeepSeek, Groq, Mistral, xAI
- **On your own PC, no key needed:** KoboldCpp, Ollama, LM Studio
- **Custom:** any service with an OpenAI-compatible address

## Privacy

- **Text you check goes to the service you chose.** With AI off, it goes to the public LanguageTool server, unless you set your own.
- **Reply drafts** also send recent messages from that conversation, including what the other person wrote. In other plugins, that is the message you copied, or the open AetherLove chat if you turned that on. **Ask the AI**, **Catch me up**, **Friend memory** and **Write with AI** (Say hello again) send lines from your chat logs. **Sounds like me** sends examples of your own messages.
- **Off until you turn them on:** checking while you type, reading AetherLove chats, automatic reply drafts, Sounds like me, game-aware replies, voice typing, Friend memory, Catch me up, the tone check and Write with AI.
- **Voice** is recorded only while you hold the key, then sent to the speech service you chose.
- **Chat logs are on by default** and saved as plain text on your PC, along with your notes, settings and API keys. You can turn the logs off.
- With an AI running on your own PC, your text stays there. Voice typing has its own service setting.

## Good to know

- AI can make mistakes. Read a suggestion before you send it.
- This is a personal project, not an official Dalamud plugin. It isn't made or supported by Square Enix or the Dalamud team.
- Third-party tools are against the game's terms of service. Use it at your own risk.

## For developers

**Build it:** install the .NET 10 SDK and XIVLauncher with Dalamud, then run `build.bat` or `dotnet build GrammarChat.csproj -c Release`.

**Publish an update:**
1. Raise `<Version>` in `GrammarChat.csproj` and the window title in `PluginUi.cs`, and add an entry at the top of `CHANGELOG.md`.
2. Push to `main`. GitHub builds it and publishes the release, and Dalamud offers the update in game.

If the version wasn't raised, the push is only checked and nothing is published.
