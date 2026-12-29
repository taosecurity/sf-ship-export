"""Makes one web page from a README.md, for "Read Me" in the program's Help menu.

    python -I tools/readme_html.py <README.md> <out.html> --version 0.1.2 --repo https://github.com/<owner>/<name>

The page needs no network and no other file: the pictures are inside it. Links to other files of the repo go to that
version on GitHub, because a PC may have no program for them. Without --repo they stay links to the files beside the page.

It knows the Markdown that our READMEs use: headings, paragraphs, "- " and "1. " lists, tables, ``` blocks, a picture in
a line of its own, links, <https://...>, **bold**, and `code`. It stops at anything else and names the line, so that a
page with raw marks in it is never made.
Exit 0 = made, 1 = stopped (nothing written).
"""
import argparse
import base64
import html
import re
import sys
from pathlib import Path

STYLE = """
:root { color-scheme: light dark; --back: #F7F9FC; --text: #1B1F27; --quiet: #454545; --line: #C6CFDC; --box: #E6EBF3; --link: #1F5E9E; }
@media (prefers-color-scheme: dark) { :root { --back: #1B1F27; --text: #D4D4D4; --quiet: #9C9C9C; --line: #343C4B; --box: #232935; --link: #6FA3D6; } }
body { max-width: 60rem; margin: 2rem auto; padding: 0 1.25rem; background: var(--back); color: var(--text); font: 1rem/1.55 "Segoe UI", system-ui, sans-serif; }
h1, h2, h3, h4 { line-height: 1.25; margin: 1.8em 0 .5em; } h1 { margin-top: 0; } h2 { border-bottom: 1px solid var(--line); padding-bottom: .25em; }
a { color: var(--link); } li { margin: .35em 0; }
code, pre { font-family: Consolas, "DejaVu Sans Mono", monospace; font-size: .92em; background: var(--box); border-radius: 4px; }
code { padding: .1em .3em; overflow-wrap: anywhere; } pre { padding: .8em 1em; overflow-x: auto; } pre code { padding: 0; overflow-wrap: normal; }
table { border-collapse: collapse; width: 100%; } th, td { border: 1px solid var(--line); padding: .4em .6em; text-align: left; vertical-align: top; } th { background: var(--box); }
img { max-width: 100%; height: auto; border: 1px solid var(--line); }
"""

CODE = re.compile(r"`([^`]+)`")
PICTURE = re.compile(r"!\[([^\]]+)\]\(([^)\s]+\.png)\)")
ITEM = re.compile(r"(- |\d+\. )")
# What may still stand in a line once code, links and bold are taken out. A mark that is left over isn't text.
LEFT_OVER = re.compile(r"[`*<\\]|\]\(|!\[|\b_\w|~~")


class Stop(Exception):
    """The README has something that this script doesn't know."""


def address(target: str, repo: str, version: str) -> str:
    if target.startswith("https://"):
        return target
    if re.fullmatch(r"#[\w-]+", target):
        return target
    if re.fullmatch(r"[\w./-]+", target) and ".." not in target and not target.startswith("/"):
        return f"{repo}/blob/v{version}/{target}" if repo else target
    raise Stop(f"the link target {target!r}")


def inline(text: str, repo: str, version: str) -> str:
    """The marks inside a line. Finished pieces are put aside, so that no mark in them is read again."""
    done: list[str] = []

    def keep(piece: str) -> str:
        done.append(piece)
        return f"\x00{len(done) - 1}\x00"

    text = CODE.sub(lambda m: keep(f"<code>{html.escape(m[1])}</code>"), text)
    text = re.sub(r"<(https://[^>\s]+)>", lambda m: keep(f'<a href="{html.escape(m[1])}">{html.escape(m[1])}</a>'), text)
    text = re.sub(r"(?<!!)\[([^\]]+)\]\(([^)\s]+)\)",
                  lambda m: keep(f'<a href="{html.escape(address(m[2], repo, version))}">') + m[1] + keep("</a>"), text)
    text = re.sub(r"\*\*(.+?)\*\*", lambda m: keep("<strong>") + m[1] + keep("</strong>"), text)
    if m := LEFT_OVER.search(text):
        raise Stop(f"the mark {m[0]!r}")
    text = html.escape(text, quote=False)
    while "\x00" in text:
        text = re.sub(r"\x00(\d+)\x00", lambda m: done[int(m[1])], text)
    return text


def anchor(title: str) -> str:
    """The name GitHub gives a heading, so that a link to it works in both places."""
    return re.sub(r"[^\w\- ]", "", title.replace("`", "").lower()).replace(" ", "-")


def body(markdown: str, folder: Path, repo: str, version: str) -> str:
    lines = markdown.replace("\r\n", "\n").split("\n")
    out: list[str] = []
    at = 0

    def text(s: str) -> str:
        return inline(s, repo, version)

    def cells(row: str) -> list[str]:
        # A | inside `code` isn't the edge of a cell.
        hidden = CODE.sub(lambda m: m[0].replace("|", "\x01"), row.strip())
        if len(hidden) < 2 or not hidden.startswith("|") or not hidden.endswith("|"):
            raise Stop("a table row without | at both ends")
        return [c.strip().replace("\x01", "|") for c in hidden[1:-1].split("|")]

    try:
        while at < len(lines):
            line = lines[at]
            if not line.strip():
                at += 1
            elif line.startswith("```"):
                end = next((i for i in range(at + 1, len(lines)) if lines[i].rstrip() == "```"), None)
                if end is None:
                    raise Stop("a ``` block without an end")
                out.append("<pre><code>" + html.escape("\n".join(lines[at + 1:end]), quote=False) + "</code></pre>")
                at = end + 1
            elif m := re.fullmatch(r"(#{1,4}) (.+)", line):
                size = len(m[1])
                out.append(f'<h{size} id="{html.escape(anchor(m[2]))}">{text(m[2])}</h{size}>')
                at += 1
            elif m := PICTURE.fullmatch(line.strip()):
                data = base64.b64encode((folder / m[2]).read_bytes()).decode("ascii")
                out.append(f'<p><img alt="{html.escape(m[1])}" src="data:image/png;base64,{data}"></p>')
                at += 1
            elif line.startswith("|"):
                head = cells(line)
                if at + 1 >= len(lines) or not re.fullmatch(r"\|(:?-+:?\|)+", lines[at + 1].replace(" ", "")):
                    raise Stop("a table without its |---| line")
                out.append("<table>\n<tr>" + "".join(f"<th>{text(c)}</th>" for c in head) + "</tr>")
                at += 2
                while at < len(lines) and lines[at].startswith("|"):
                    row = cells(lines[at])
                    if len(row) != len(head):
                        raise Stop(f"a table row with {len(row)} cells under {len(head)} headings")
                    out.append("<tr>" + "".join(f"<td>{text(c)}</td>" for c in row) + "</tr>")
                    at += 1
                out.append("</table>")
            elif m := ITEM.match(line):
                kind = "ul" if m[1] == "- " else "ol"
                out.append(f"<{kind}>")
                while at < len(lines) and (m := ITEM.match(lines[at])) and (m[1] == "- ") == (kind == "ul"):
                    first, words = at, [lines[at][m.end():]]
                    at += 1
                    while at < len(lines) and lines[at].startswith(" " * m.end()):
                        if ITEM.match(lines[at].strip()) or lines[at].strip().startswith(("```", "|")):
                            raise Stop("a list or block inside a list")
                        words.append(lines[at].strip())
                        at += 1
                    if at < len(lines) and lines[at].strip() and not ITEM.match(lines[at]):
                        raise Stop(f"a line that isn't indented under the list entry of line {first + 1}")
                    out.append(f"<li>{text(' '.join(words))}</li>")
                out.append(f"</{kind}>")
            elif line[0] in " \t>=" or re.match(r"[*+] |---|#|!\[", line):
                raise Stop(f"a line that starts with {line[:4]!r}")
            else:
                words = []
                while at < len(lines) and lines[at].strip() and not re.match(r"```|\||#{1,4} |!\[", lines[at]):
                    if words and ITEM.match(lines[at]):
                        raise Stop("a list without an empty line before it")
                    words.append(lines[at].strip())
                    at += 1
                out.append(f"<p>{text(' '.join(words))}</p>")
    except Stop as e:
        raise Stop(f"near line {min(at, len(lines) - 1) + 1}: {e} isn't known to readme_html.py. Write it another way, or teach the script.") from None
    return "\n".join(out)


def page(readme: Path, repo: str, version: str) -> str:
    markdown = readme.read_text(encoding="utf-8")
    m = re.match(r"# (.+)", markdown)
    if not m:
        raise Stop("near line 1: a README that doesn't start with its title isn't known to readme_html.py.")
    return (f'<!DOCTYPE html>\n<html lang="en">\n<head>\n<meta charset="utf-8">\n'
            f'<meta name="viewport" content="width=device-width, initial-scale=1">\n'
            f"<title>{html.escape(m[1])} {html.escape(version)}: Read Me</title>\n<style>{STYLE}</style>\n</head>\n<body>\n"
            f"{body(markdown, readme.parent, repo, version)}\n</body>\n</html>\n")


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(description="Make one web page from a README.md.")
    ap.add_argument("readme", type=Path)
    ap.add_argument("out", type=Path)
    ap.add_argument("--repo", default="", help="the repo's address on GitHub, once it is public")
    ap.add_argument("--version", required=True, help="the version, whose tag is v<version>")
    a = ap.parse_args()
    try:
        made = page(a.readme, a.repo.rstrip("/"), a.version)
    except (Stop, OSError) as e:
        print(f"RESULT: STOPPED ({a.readme}: {e})")
        return 1
    a.out.write_text(made, encoding="utf-8", newline="\n")
    print(f"RESULT: MADE {a.out} ({a.out.stat().st_size:,} bytes)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
