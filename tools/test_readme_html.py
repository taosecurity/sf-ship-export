"""Tests for readme_html.py. Run: python -I tools/test_readme_html.py"""
import base64
import os
import re
import sys
import tempfile
import unittest
from html.parser import HTMLParser
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import readme_html  # noqa: E402

REPO = "https://github.com/someone/some-tool"
ROOT = Path(__file__).resolve().parent.parent


def made(markdown: str, repo: str = REPO, folder: Path = Path(".")) -> str:
    return readme_html.body(markdown, folder, repo, "1.2.3")


class Reader(HTMLParser):
    """Reads a page as a browser does: its text, its tags, and whether each one is closed."""
    ALONE = {"meta", "img"}

    def __init__(self, page: str):
        super().__init__()
        self.open, self.tags, self.words = [], [], []
        self.feed(page)

    def handle_starttag(self, tag, attrs):
        self.tags.append((tag, dict(attrs)))
        if tag not in self.ALONE:
            self.open.append(tag)

    def handle_endtag(self, tag):
        assert self.open and self.open[-1] == tag, f"</{tag}> closes {self.open[-1:]}"
        self.open.pop()

    def handle_data(self, data):
        if not {"style", "title"} & set(self.open):
            self.words.append(data)


class ReadmeHtmlTests(unittest.TestCase):
    def test_marks_in_a_line(self):
        self.assertEqual(made("A **bold `x<y` word**, [a link](https://a.example/?a=1&b=2), and <https://b.example>."),
                         '<p>A <strong>bold <code>x&lt;y</code> word</strong>, <a href="https://a.example/?a=1&amp;b=2">a link</a>, '
                         'and <a href="https://b.example">https://b.example</a>.</p>')
        self.assertEqual(made("**[Bold link](https://a.example)** & `**code**`"),
                         '<p><strong><a href="https://a.example">Bold link</a></strong> &amp; <code>**code**</code></p>')

    def test_a_link_to_a_file_goes_to_the_version_or_stays_beside_the_page(self):
        self.assertIn(f'href="{REPO}/blob/v1.2.3/PRIVACY.md"', made("[P](PRIVACY.md)"))
        self.assertIn('href="PRIVACY.md"', made("[P](PRIVACY.md)", repo=""))

    def test_lists_tables_blocks_and_headings(self):
        self.assertEqual(made("- **One.** First\n  goes on.\n- Two"), "<ul>\n<li><strong>One.</strong> First goes on.</li>\n<li>Two</li>\n</ul>")
        self.assertEqual(made("1. One\n2. Two\n   more"), "<ol>\n<li>One</li>\n<li>Two more</li>\n</ol>")
        self.assertEqual(made("| A | B |\n|---|---|\n| `a|b` | c |"),
                         "<table>\n<tr><th>A</th><th>B</th></tr>\n<tr><td><code>a|b</code></td><td>c</td></tr>\n</table>")
        self.assertEqual(made("```\n> a <b>\n\n# no heading\n```"), "<pre><code>&gt; a &lt;b&gt;\n\n# no heading</code></pre>")
        self.assertEqual(made("### What it can't do: `x`"), '<h3 id="what-it-cant-do-x">What it can\'t do: <code>x</code></h3>')

    def test_a_picture_is_inside_the_page(self):
        with tempfile.TemporaryDirectory() as temp:
            Path(temp, "a.png").write_bytes(b"made up")
            self.assertEqual(made("![A window](a.png)", folder=Path(temp)),
                             f'<p><img alt="A window" src="data:image/png;base64,{base64.b64encode(b"made up").decode()}"></p>')

    def test_it_stops_at_what_it_does_not_know_and_names_the_line(self):
        for bad in ("a *word*", "an unclosed `mark", "<b>x</b>", "> a quote", "- one\n  - two", "```\nno end", "| a |\n| b |",
                    "| a | b |\n|---|---|\n| c |", "words\n- no line between", "[a](../b.md)", "[a](http://a.example)",
                    "* a star", "    indented", "a ![small picture](a.png) in a line", "#No space", "![a photo](a.jpg)", "![a](a.png) and words", "- a\nnot indented"):
            with self.subTest(bad), self.assertRaises(readme_html.Stop) as e:
                made("Fine.\n\n" + bad)
            self.assertRegex(str(e.exception), r"^near line [3-6]: ")

    def test_our_own_readme(self):
        page = readme_html.page(ROOT / "README.md", REPO, "1.2.3")
        reader = Reader(page)
        self.assertEqual(reader.open, [])
        # nothing is loaded from anywhere: a picture is in the page, and there is no script or style from outside
        self.assertTrue(all(a["src"].startswith("data:image/png;base64,") for t, a in reader.tags if t == "img"))
        self.assertEqual({t for t, _ in reader.tags} & {"script", "link", "iframe"}, set())
        # every word of the README is in the page, in its order (a browser writes the numbers of a list itself)
        text = (ROOT / "README.md").read_text(encoding="utf-8")
        text = re.sub(r"!\[[^\]]*\]\([^)]*\)|\]\([^)]*\)|^```$|^\|[-|]+\|$|^\d+\. ", " ", text, flags=re.M)
        words = lambda s: re.findall(r"\w+", s)  # noqa: E731
        self.assertEqual(words(" ".join(reader.words)), words(text))


if __name__ == "__main__":
    unittest.main()
