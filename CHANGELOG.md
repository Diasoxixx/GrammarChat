# 0.66.0
**Replies in other plugins.** Copy a message in any plugin, click in the box you type in, and press Ctrl+R. Say how to answer, and the draft shows next to the window. Click it to put it in the box. You send it yourself.

**Reply button.** While you type in another plugin's chat, a Reply button shows beside its window. In AetherLove it knows the match chat and Messenger once you let it read them; until then it shows for any box there that takes several lines. For another plugin, tick "This is a chat" once in the reply window or the Replies tab. Noticing a chat sends nothing. Turn the button off in the Replies tab.

**AetherLove.** Grammar Chat can read the chat you have open in AetherLove, in the match chat and the Messenger app, so there is nothing to copy. It is off; turn it on in the Replies tab. When you ask for a draft, the newest messages, also what the other person wrote, go to your AI service. Nothing is saved.

Changed:
- Ctrl+R in another plugin's text box drafts a reply for that plugin. Before, it answered your latest tell.

# 0.65.0
**Swap to party chat.** Each tell window has two buttons at the top: the person and Party. Press Party and the same window shows party chat; press the name to go back. What you typed stays with the chat you typed it in, and a new tell shows as a number on the name. With conversations in tabs, a Party button opens the Party tab.

# 0.63.0
**Quick phrases that fill in.** Write {name}, {me}, {job}, {place}, {world} or {time} in a quick phrase, and it is filled in when you pick it: "Hi {name}, I'm in {place}". The Phrases menu shows the finished text, and it only goes in your message box. The list is under Quick phrases in the Messenger tab.

**Why this change.** In Review changes, point at a change to see a short rule when there is one: "don't = do not", "their = it belongs to them", or "a sentence starts with a capital". Simple rules for English on your PC, without the AI. When it isn't sure, it says nothing.

**Backup.** A new page that keeps your settings, styles, shortcuts, notes, reminders, mistakes and Friend memory in one file on your PC, and puts them back when you ask. Useful before a big change, or to move to another PC. API keys and chat logs are left out. Restoring first makes a copy of what you have, and keeps the API keys you typed.

**What's new.** A page that lists the latest features, each with its on/off switch and a button that takes you to it. The window starts on it once after an update that adds something. It never opens by itself.

**Self-test.** A new page that shows whether Grammar Chat works with your game: reading the chat bar and its channel, shortcuts, the microphone, your AI service, the logs and the reminder sound. "Copy report" makes a short text to share when something is wrong, without names, messages or keys. Nothing is sent to chat.

**Find a setting.** A search box at the top of the menu. Type a word like "sound", "color" or "caps", and click a result to go straight to it.

**Tone check.** Get a warning when a message may sound harsher than you mean: all capitals, insults, blaming, or a lone "whatever". A messenger window waits for a second Enter, and the chat bar shows a note above it. "Use small letters" fixes the capitals, and "Make it friendlier" asks the AI, only when you press it. The check itself is a set of simple rules for English on your PC. It is off; turn it on in the Smart tab.

**Say hello again.** The Today page shows friends you used to talk to a lot and haven't for two weeks or more, with the last thing said. Press Write for a short line, change it as you like, and put it in your message box. You press Enter yourself. It works from the chat logs on your PC, without the AI. If you want, turn on a "Write with AI" button in the settings at the bottom of the page.

**Reminders.** The Today page finds plans in your chats, like "raid tomorrow at 8" or "19:00 ST", and offers to remind you. You can also right-click a message in a messenger window, or type your own. A small window, a sound and a line only you see come up 10 minutes before, with "In 10 minutes" to put it off. Server time is turned into your own. It works on your PC without the AI, nothing is set until you press Remind me, and nothing is sent.

**My mistakes.** A new page that shows what you get wrong most, counted from the grammar suggestions you take: words, missing capitals and punctuation, with a short rule for the ones people mix up (your and you're, then and than). "Fix as I type" adds a word to your autocorrect shortcuts. It stays on your PC, uses no AI credit, and keeps only the words, not your messages. Turn it off on the page itself.

**Catch me up.** Come back to a busy chat and get a short summary: what needs you first, then plans and what people talked about. Turn it on in the Smart tab. A messenger window then offers it after 8 or more messages since you last wrote, and it is in the window's right-click menu. The messages go to your Reply model only when you press it, for a little credit, and nothing is sent to chat.

**Person card.** A small window about someone you chat with: your note (type in it to change it), when you last talked and the last things you both said, what comes up a lot, when you mostly talk, and what Friend memory knows. Open it by clicking a name on the Today page, or by right-clicking someone in the game, the history browser or their messenger window. It comes from the chat logs on your PC, without the AI.

**Today page.** A new first page in the window (or type /gim today):
- Who is waiting for your answer, with what they said. Questions come first, and a "ty" or "see you" doesn't count.
- Questions of yours that nobody answered yet, and everyone you talked to today.
- With Friend memory on, what to ask your friends about.
- Answer opens their window, Read opens the whole conversation, and Done takes them off the list until there is a new message.
- It reads the chat logs on your PC, without the AI.

**Wrong chat warning.** Grammar Chat tells you when a message looks meant for someone else:
- A tell just came in, you haven't answered it, and you're typing in a channel where nobody is talking.
- A tell to one person starts with somebody else's name ("hey Aya, are you there").
- Private words or an email address in a channel everyone can read.
- A command that lost its slash ("p/ hello", "tell Aya Kai@Omega hi"), or a command typed in a messenger window.

In a messenger window the message waits: press Enter again to send it anyway, or move it to the right person's window. In the game's chat bar a note shows above the bar, with a button that changes who it's for. It works without the AI, nothing leaves your PC, and nothing is sent by itself. It is on; turn it off in the Smart tab.

Fixed:
- A tell that comes in while you are in another program counts as unread and plays its sound, also when its window was the last one you used in the game.
- Pressing Enter in a messenger window while you aren't logged in keeps your message. Before, it was gone.
- Review changes works for Japanese and Chinese. The whole message was one single change; now only what differs is.
- A long change in Review changes no longer runs off the edge of the window. Point at it to read all of it.
- A damaged file for reminders, mistakes, usage or Friend memory is kept next to the new one as ".broken". Before, it was overwritten and there was nothing left to rescue.
- A chat message is no longer missing from your log when another program, or a second game client, is using that log at the same moment.
- The Today page reads only the end of each chat log. Before, it read every recent log from start to finish each time a message came in while the window was open, which was slow with years of chat.
- When a game update breaks one part of Grammar Chat, the other parts keep working. Before, one failure could stop the shortcuts too.
- Rewrite and Translate work right away while a live grammar check is still running. Before, the click did nothing.
- A person card no longer stays empty when that chat log was busy as you opened it.
- OpenAI (GPT-5 and newer) and Gemini 2.5 Flash keys: with Thinking off, these models are now told not to think. They did it anyway, which made answers slow and sometimes cut them off.
- Autocorrect shortcuts work for words on the ignored list. "brb=be right back", the example in the settings, did nothing because brb is on that list from the start.
- Undoing a shortcut with Backspace sticks, instead of being replaced again at the next space.
- Undoing "dont" to "don't" and the like is remembered after a restart too.
- "Always keep" in Review changes saves the word without the comma or full stop after it, so it really is kept.
- Raising "Messages shown" shows the older messages in windows that are already open.
- "Click again to delete" is called off when you go to another page.
- Voice typing with your own server no longer sends it the key you saved for a different custom AI server.
- A note typed just before the game or the plugin closes is saved.
- "Ask" on a friend reminder no longer ticks it off when the line did not fit in your message.
- Forgetting someone while the AI was still reading your chat with them no longer brings the memory back.
- A chat log that is open for writing in another program can still be read.
- The history search no longer says "Searching..." forever after you close the window during a search.
- Saying just "thank you" or "bye" with voice typing is typed now, instead of being thrown away as background noise.
- /gim aya kai@omega opens Aya Kai@Omega, with the capitals the name really has.
- "Copied" only shows when the text really is on the clipboard.
- Something you told Friend memory to forget no longer comes back when it was reading that chat at the same moment.
- A chat log that Windows won't let the plugin open no longer stops the message from reaching its window.
- Messenger windows go to the newest message when you send something, even if you had scrolled up.
- A messenger window you closed no longer plays the new message sound.
- Links that end in a bracket, like wiki pages for "Titan_(Hard)", open the right page.
- "Test the connection" no longer fails for models that think before they answer.
- Things you marked as done in Friend memory stay done when the same chat is read again.
- Chat logs, usage and exports always write dates the same way. With some Windows languages (Thai, Persian, Finnish) the year or the time came out differently, which broke sorting and searching by day.
- The Chat logs page shows the newest 200 messages instead of drawing the whole log on every frame, and the settings no longer read the log folder on every frame.
- Turning the plugin off while the microphone is recording can no longer crash the game.
- A usage counter that can't be saved no longer makes a check fail, and a crash while saving no longer resets it.
- Local models that only close their "thinking" part no longer show it in suggestions.

# 0.49.1
- History browser: right-click someone in the people list to open them in the messenger, copy their name or delete the conversation. Deleting asks first, because it can't be undone, and can also remove your note and what is remembered about them. An open messenger window for them is emptied too.

# 0.49.0
Every window went through a visual check, and the ones that wasted or lost space were rebuilt.
- History browser: people, Search and Ask AI are now on the left, and the conversation always has the whole right side. Before, an open search left no room for the conversation, so jumping to a message happened out of sight.
- Search results show the person, the time and two lines of the message. Clicking one, or a line the AI used, jumps to that exact message and highlights it.
- The people list shows when you last talked, your note or the number of messages; point at someone for the rest. Sort by last talked, first talked, name or most messages.
- Settings have a menu on the left with full names instead of tabs that were cut off ("Gra...", "Conn..."). Each page remembers how far you scrolled.
- The suggestion popups (chat bar, other plugins and game boxes) show whole suggestions on as many lines as they need, and never leave the screen.
- The small squashed buttons everywhere are replaced with ones that match the boxes next to them.
- Long hover tips wrap. Labels that ran off the edge are shorter, and recent people wrap onto more rows.
- What is remembered about a friend scrolls in its own space in the history browser.

# 0.48.4
- The plugin's icon stays in Dalamud's plugin list after installing.

# 0.48.3
- Messenger windows: suggestions, drafts and the status line wrap and show in full, instead of running off the right edge. When there are many, they scroll in their own space, so the messages and buttons stay in the window.
- "Review changes" is now a button in the row under the message box (the eye), which leaves more room for messages.
- In narrow windows Check and Draft reply keep their words; the other buttons become icons first. The two style menus fill the row, so their names are not cut off.
- Wrapping is worked out again when the game or Dalamud changes its font, for messages and the message box.

# 0.48.2
- Messenger windows: the Check, Draft reply, Rewrite and Phrases buttons are redrawn as one matching row with icons, the same height as the menus below. A turning circle shows when a check or a draft is running. In a narrow window only the icons show; hover one to see what it does.

# 0.48.1
Nothing new to learn: this version makes what is already there work better.
- Grammar checks: if your message is already correct, the AI's suggestions say so ("Already correct. Other ways to say it"). Live checks stay quiet then.
- Suggestions no longer show the AI's introductions, labels, quotes or thinking as if they were your message. This mostly helps local models.
- Changed your text while a check was running? Press the shortcut again and the new text is checked right away; before, nothing happened. Pressing it during a live check shows that check instead of paying for a second one.
- Picking a suggestion in the messenger no longer sets off another live check of it.
- Drafted replies are told how long they may be. One that is still too long is shortened at a sentence instead of being thrown away.
- Replies drafted from the chat bar also use the messenger's saved tells.
- Every copy button now waits quietly for a busy clipboard, so none of them can show "Some other application is using the clipboard".
- Clearer errors: the service's own message instead of raw data, and a plain note when the AI on your PC isn't running. Short outages at more services get the automatic second try.
- Text selection: dragging upwards from the newest message scrolls properly, and Ctrl+C works whether or not a text box was used before.
- History browser: a message arriving while you read no longer throws you to the end.
- /em messages can be checked too.

# 0.48.0
- Tell windows, party/channel windows and the history browser: you can select the text of messages by dragging (across several messages too), copy it with Ctrl+C or right-click > Copy selected text, and click web links (http, https and www.) to open them in your browser. Right-click a link for Open link or Copy link. Hover a link to see where it goes.
- In the history browser, with "Search this conversation" on, a plain click on a message still jumps to it in the whole conversation; dragging selects text instead.
- The text is now drawn by the plugin itself so it can be selected; look, colours and wrapping should stay the same.

# 0.47.4
- History browser: when "Search this conversation" is filtering the list, click a message to see it in the whole conversation. The filter is cleared, the list scrolls to that message and highlights it.

# 0.47.3
- History browser: the jump to a search result works even if "show the whole conversation" is off in the messenger settings, and the highlight is kept when the log is read again.

# 0.47.2
- History browser: click a search result and the whole conversation opens, scrolled to that message and highlighted, so you can read what was said before and after it. (It used to open that day filtered to the search word.) Pick another contact, or search again, to clear the highlight.

# 0.47.1
- Updates now come from one place: github.com/Diasoxixx/GrammarChat. Nothing else changed in the plugin.

# 0.47
- Game words stay as you wrote them. Grammar checks now know they are FFXIV chat. Game slang and short forms (mit, LB3, o7, MSQ, ilvl, glam, job names...), the game's own names (places, duties, jobs, peoples, NPCs, enemies, items, mounts, minions), the names of people you chat with, your party and yourself, and your own words are found in each message, and the AI is told to keep exactly those. Fixing their capital letters is still allowed, and so is a plural.
- Suggestions that change a protected word anyway are hidden (the popup says which word). When every suggestion did, the AI is asked once more, naming the word. Checks without the AI (LanguageTool) skip those words too.
- Grammar tab, "Game words": switch each source on or off, edit "My words" (moved here from the LanguageTool settings, it was "Ignored words"), and try a message to see which words are kept. Right-click a change in Review changes to add your word to My words.
- Everyday English words that are also names (Rose, Titan) only count as names when written with a capital mid-sentence; job short names that are words (WAR, ARM) only in capitals.
- Voice typing (Smart tab, off by default). Hold Alt+V (change it in Keys) and speak; let go and what you said is typed where you are typing: the chat bar, a messenger window, another plugin's box or a game box. A small window shows it's listening, with a level meter. Speech-to-text by Groq (free tier), OpenAI, or your own Whisper server; choose the microphone and, if you like, the language. Game names are passed along to help the spelling. Silence isn't sent. "Check grammar right after" runs the check as soon as it's typed. Your voice is only recorded while you hold the key.
- Friend memory (Smart tab, off by default). After a chat in tells goes quiet, your Reply model reads the new lines and keeps a short list about that friend: an exam on Friday, a job they're levelling, a house they're decorating. When they message you again, a "Remember:" line shows in their messenger window with Ask (puts a follow-up question in the message box, not sent), Done and Not now, and an optional reminder in the game chat that only you see. Reply drafts for that person can bring it up. The history browser shows what is remembered, with Done, Forget and "Learn from this chat now". Stored in friend-memory.json on your PC.

# 0.46
- Rebind keys. New "Keys" tab: click a shortcut, then press the new keys (Esc cancels). You can change "Check grammar" (Ctrl+G), "Draft a reply" (Ctrl+R) and "Use suggestion 1 to 5" (Ctrl+1 to 5), put each back to default, or turn it off (its button, or a click on a suggestion, still works).
- The new keys work everywhere the old ones did: the chat bar, messenger windows, other plugins' text boxes and the game's own boxes. Suggestion chips, tooltips and hints show your keys.
- The suggestion shortcuts now also work in the chat bar's popup while you type in the chat bar.
- Modifiers must match exactly, so Ctrl+G and Ctrl+Shift+G can be different shortcuts.
- Safety rules: a letter, number or symbol needs Ctrl or Alt with it, so a shortcut never types into your message. Ctrl+Alt with those isn't allowed (AltGr types characters like @ on AZERTY and many other layouts). Enter, Tab, Backspace, Delete, the arrows and Ctrl+A, C, V, X, Y, Z are kept for editing. Alt+F4 is refused. Two actions can't share a shortcut. F-keys and the like work on their own. Symbol keys are named as your keyboard layout shows them.
- When putting text into another plugin's box, Grammar Chat now waits for Shift and Alt to be let go too (not just Ctrl), so a shortcut with Shift or Alt doesn't mix into the keys it presses for you.

# 0.45
- "Capitalize the first letter I type" now works in other plugins' boxes too (AetherLove, Aetherphone, any plugin), with "Text boxes in other plugins" on. When a message starts with a lowercase letter you just typed (after /tell Name and the like too), it becomes a capital. Backspace right after keeps the small letter for that message. Password and read-only boxes are left alone, and nothing touches the clipboard.

# 0.44
- Fixes "Some other application is using the clipboard. Try again later." when clicking a suggestion for AetherLove, Aetherphone or other plugins. That message comes from Dalamud when another program (often Windows clipboard history or a clipboard manager) holds the clipboard at the same instant, and each click used the clipboard about six times in a row.
- Putting a suggestion into a plugin's box no longer uses the clipboard at all: a real Ctrl+A selects the text, then the suggestion is typed into the box through ImGui's own typing input.
- Reading a box (Ctrl+G) still copies once, but Grammar Chat now uses the Windows clipboard directly: when it's busy, it quietly tries again a moment later instead of showing an error, and no marker is written to the clipboard first. If the copy itself was blocked, it tries once more. Your clipboard is put back a moment after.
- Typing in the box after Ctrl+G (or while it's checking) closes the suggestions, since they no longer match your text.

# 0.43
- "Review changes" can be switched off: Grammar tab, "Show the Review changes button with suggestions" (on by default). Off hides the button in messenger windows, the game chat bar popup and the popup for other windows. Clicking a suggestion or pressing Ctrl+1 to 5 still takes it whole either way.

# 0.42
- Left-click a suggestion to put it straight into another plugin's box (AetherLove, Aetherphone, any plugin), like the tell windows. Clicking the popup takes the focus out of the box, so Grammar Chat gives it back to that same box, then selects all and pastes, and reads the box back to make sure it landed. "Use this" in Review changes works the same way. If the box can't be given its focus back (it closed, or you typed in another box since), the suggestion is copied instead and a note says so. Ctrl+1 to 5 still work.
- Other AI services, not just OpenRouter. Connection tab, "AI service": OpenRouter, OpenAI, Anthropic (Claude), Google Gemini, DeepSeek, Groq, Mistral, xAI, models on your own PC (KoboldCpp, Ollama, LM Studio: no key, nothing leaves your PC), or Custom for any OpenAI-compatible address. Each service keeps its own key and models, so switching back and forth loses nothing. Picking a service the first time fills in an example model; check that service's model list for current names.
- "Test the connection" sends one tiny request and shows whether the service, key and model work.
- When a service refuses an option by name (newer OpenAI models want max_completion_tokens, some models only allow their own temperature), the request is fixed and sent again by itself. OpenRouter-only options (thinking level) are only sent to OpenRouter; elsewhere a thinking level is only sent when Thinking is on.
- Clearer errors: a refused key, an unknown model or address, no credit, and services that only accept their own approved apps.
- The usage counter still counts tokens for every service. Only OpenRouter reports the cost.

# 0.41
Grammar checks in any text box, not just the chat bar. The old "other plugins" support did not work and is gone; this is a new way of doing it.
- Plugin text boxes (AetherLove, Aetherphone, any plugin): type in the box and press Ctrl+G. Once you let go of the keys, Grammar Chat presses Ctrl+A and Ctrl+C for you to read the box through the clipboard, then puts your clipboard back. Ctrl+1 to 5 put a suggestion in the same way (Ctrl+A, Ctrl+V), after checking the box still holds the same text. It does what you would do by hand, so it does not depend on how a plugin draws its box.
- Built against how AetherLove and Aetherphone draw their boxes (their published source): both use ImGui's normal text box, and both wrap long text by putting line breaks you never typed into the box. Aetherphone adds a break after the space at each wrap; AetherLove swaps that space for a break. Those breaks are taken out before checking, so a wrapped message isn't treated as several lines. "Line breaks in plugin boxes" can be set to keep every break or turn them all into spaces instead.
- After putting a suggestion in, the box is read back to make sure it landed. If the box refused it, or only took part of it (length limit), a note says so and the full text is left on your clipboard.
- Clicking a suggestion in the popup copies it (clicking takes the focus out of the plugin's box). Click back into the box and press its Ctrl+number. "Use this" in Review changes makes your mix Ctrl+1.
- Every plugin window is allowed by default. "Only windows named" and "Skip windows named" take comma-separated names. The old "Messenger" filter is cleared once.
- The game's own text boxes: Ctrl+G also works in the game's boxes other than the chat bar, such as the party finder comment, mail and search info. They are read and written directly, so a click works there too. Line breaks are kept. Boxes with auto-translate phrases or item links are left alone. Putting a suggestion in takes the focus off the box; click it again to keep typing.
- Text with several lines (a letter, a profile, a long message) is checked as one piece and keeps its line breaks, and Review changes shows line breaks too.
- The popup sits beside the plugin window (or above a game box) so it doesn't cover what you type, and names the window. Password boxes can't be read.
- Settings (Grammar tab, "Other text boxes") show the last box you typed in, so you can see whether a box is picked up.

# 0.40
New "Smart" tab. All three features are off until you turn them on, and none of them sends anything to chat for you.
- Sounds like me. Replies (and, if you also tick it, grammar checks) learn how you write from your own messages in the chat logs: a few real examples plus habits such as short messages, lowercase starts, no full stops, slang you use. "See what is sent" shows the exact text. It needs your chat logs to be on, and those example messages go to the model with each request.
- Game-aware replies. A reply can know your job and level, your world, where you are, whether you are in a duty, in combat, crafting, gathering, fishing or queueing, your party's jobs, and your local time, so it can say true things like "in a duty, back in 10". It is read from your game every couple of seconds and shown in "See what is sent". The model is told to use it only when it helps and never to invent more.
- Ask your logs. In the history browser, "Ask the AI" answers a question like "what time did Aya say raid was?" from the open conversation or from every log. The answer points to the lines it used, and clicking one opens that day. When a log is too big to send whole, only the lines matching your question (with their neighbours) and the newest lines are sent, up to the limit you set in the Smart tab. Uses your Reply model.

# 0.39
- Search all logs. In the history browser, "Search all logs" finds a word or phrase in every conversation. You can limit it to one person (or a note) and to a range of dates (2026-12-20 style, either end can be empty). Results are newest first, up to 500. Click one to open that conversation on that day with the word searched for.
- Notes on contacts. In the history browser, each contact has a note box ("raid lead, Tuesdays"). Notes show in the list, are found by "Search people or notes", and show above the messages in that person's messenger window. Right-click a messenger window and choose "Add a note to this contact" to jump to it. Notes live in the plugin's settings, never in the chat logs.
- Review changes. When there are suggestions, "Review changes" (messenger windows, the game chat bar popup and the other-window popup) shows your text next to a suggestion word by word. Each change is a button: red keeps your own words, green takes the suggestion's. Click to switch each one, then "Use this", or use "Take all" and "Take none". With several suggestions, pick which one to compare. Clicking a suggestion or Ctrl+1 to 5 still takes it whole.

# 0.38
- You choose which prompt replies use, and it can be one of your Grammar styles. The "Reply prompt" drop-down (Replies tab, messenger windows, and the "how should I answer?" popups) lists your reply styles first and then your Grammar styles, shown as "Grammar: Casual" and so on.
- A Grammar style is made to fit replies: it is kept word for word but presented as the writing style of the reply, with a note to ignore its "never answer the message" lines. Without that, the model would correct the message it was given instead of answering it. It is read each time a reply is drafted, so editing the style in the Grammar tab changes the replies too.
- Replies tab: when a Grammar style is chosen you can see the exact prompt that will be used, and copy it into a new reply style to edit it freely.
- /grammar replystyle <name> picks either kind; write "Grammar: name" to pick the Grammar one when both have the same name.
- If you delete a Grammar style that replies were using, replies go back to your last reply style.

# 0.37
- Replies now have selectable styles, picked the same way as the grammar styles. Built in: Default, Casual, Polite, Short, Detailed, Funny, Roleplay and Direct. Pick one in the Replies tab, where you can also edit a style, save your own under a new name, reset it or delete it.
- A "Reply:" drop-down sits next to the writing style in each messenger window, and a "Reply style" drop-down is in the "how should I answer?" popups (messenger and game chat bar), so you can switch right before drafting.
- /grammar replystyle <name> switches the reply style from chat.
- Your existing reply prompt is kept: it becomes a style called "My prompt" and stays selected.

# 0.36
- Fixed: the message box in messenger windows still scrolled sideways on one line. This Dalamud's ImGui has no word wrap option, so 0.35 quietly fell back to the single line. The box now wraps the text itself: a long message goes down onto new lines instead of sideways, the box rises to make room (up to 8 lines, or 40% of the window, then it scrolls), and it shrinks back as the text gets shorter or you send it.
- How it works: the box shows your text with a line break in place of a space wherever it wraps. Nothing is added or removed, so the cursor, selection, Backspace and undo behave as normal, and autocorrect, the grammar check, sending and Up/Down recall still see one plain line.
- Enter sends. Shift+Enter no longer adds a line break (it only ever became a space). A line break pasted in becomes a space.
- A single word wider than the whole box (a long link, or text with no spaces) cannot wrap, so that line scrolls sideways.

# 0.35
- The message box in messenger windows now wraps long messages onto new lines and grows downward (up to 5 lines, then it scrolls), instead of scrolling sideways. Enter sends, Shift+Enter adds a line break (sent as a space). If this ImGui version has no word wrap, it keeps the old single line.

# 0.34
Performance and reliability
- The game-focus check ran on every frame and created a Process object each time (autocorrect, hotkeys). It now compares against a stored process ID.
- Chat log lines are saved by a background thread instead of on the game thread. The history browser and Delete wait for pending lines first, and unloading flushes them.
- Channel lookup for every incoming chat message is a dictionary lookup, not a scan of all 24 channels.
- Message times in messenger windows are cached instead of being parsed for every visible line on every frame.
- Autocorrect keeps your ignored words as a set instead of splitting the text on every finished word.
- Reading the chat bar no longer uses LINQ on every call.

New in the messenger
- Rewrite menu: shorter, friendlier, more polite, more casual, clearer, or translate to 11 languages (English, French, Arabic, Spanish, ...). Results show like grammar suggestions: click or Ctrl+1 to 5. Needs the AI.
- Up and Down in the message box bring back what you sent before, including from earlier sessions.
- Quick phrases: a Phrases menu in each window, edited in the Messenger tab.
- A byte counter appears once a message is more than 60% of what fits in one chat message.
