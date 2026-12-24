'''
Checks the translation tables (Assets/Resources/Localization) and lists what needs work. Changes nothing.
	python DevScripts/Localization/localization_check.py

For every language other than English it prints:
	- unreadable lines and keys written twice (the game reports these too)
	- MISSING keys: in English but not in this language. The game shows them in English. Each one comes with its English text,
	  so the list can be translated directly
	- EXTRA keys: in this language but not in English. Usually a typo in the key, or a key that was renamed in English
	- PLACEHOLDER problems: a text whose {0} {1}... differ from English's. The game would show a wrong value or none
Exits with code 1 when there is a problem, 0 when everything is translated and consistent
'''

import sys
from localization_tables import load_languages, placeholders, ENGLISH


def main():
	# Language names have accents (Português, Español): print UTF-8 even where the console's default is not
	if hasattr(sys.stdout, "reconfigure"):
		sys.stdout.reconfigure(encoding="utf-8", errors="replace")

	languages = load_languages()
	english = next((l for l in languages if l.code == ENGLISH), None)
	problems = 0

	if english is None:
		print('LANGUAGE_LIST.txt has no "%s": English is required, it is every text\'s last fallback' % ENGLISH)
		return 1

	english_texts = english.texts()
	print("English: %d keys in %d tables" % (len(english_texts), len(english.tables)))

	for error in english.errors:
		print("  ERROR " + error)
		problems += 1

	for language in languages:
		if language is english:
			continue

		texts = language.texts()
		missing = [k for k in english_texts if k not in texts]
		extra = [k for k in texts if k not in english_texts]
		mismatched = [k for k in english_texts if k in texts and placeholders(texts[k].text) != placeholders(english_texts[k].text)]

		print()
		print("%s (%s): %d of %d keys translated" % (language.name, language.code, len(english_texts) - len(missing), len(english_texts)))

		for error in language.errors:
			print("  ERROR " + error)
		if not language.tables:
			print("  ERROR it has no tables")

		for key in missing:
			print('  MISSING %s   (English: "%s")' % (key, english_texts[key].text.replace("\n", "\\n")))
		for key in extra:
			print("  EXTRA %s   (not in English: a typo, or renamed in English?)" % key)
		for key in mismatched:
			print("  PLACEHOLDER %s has %s but English has %s" % (key, placeholders(texts[key].text), placeholders(english_texts[key].text)))

		problems += len(language.errors) + len(missing) + len(extra) + len(mismatched)

	print()
	print("No problems" if problems == 0 else "%d problem(s)" % problems)
	return 1 if problems else 0


if __name__ == "__main__":
	sys.exit(main())
