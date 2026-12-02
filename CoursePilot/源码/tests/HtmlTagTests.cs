using System;

namespace CoursePilot
{
    internal static class HtmlTagTests
    {
        private static void Check(string sample, string expected)
        {
            int caret = sample.IndexOf('|');
            string actual = HtmlTagPairing.ClosingTag(sample.Remove(caret, 1), caret);
            if (actual != expected) throw new InvalidOperationException(sample + " produced " + (actual ?? "(ordinary input)"));
        }

        public static int Main()
        {
            try
            {
                Check("<div|", "</div>");
                Check("<H1|", "</H1>");
                Check("<my-widget\n class=\"course\"|", "</my-widget>");
                Check("<a title=\"1 > 0\" href='#'|tail", "</a>");
                Check("<a title=\"1 | 0\">", null);
                Check("<a title='<span|x'>", null);
                Check("<a title='x < y'|", "</a>");
                Check("<!-- <em| -->", null);
                Check("<!-- <em> --><em|", "</em>");
                Check("<!DOCTYPE html|", null);
                Check("</div|", null);
                Check("<my-widget/|", null);
                foreach (string name in "area base br col embed hr img input link meta param source track wbr".Split(' '))
                    Check("<" + name.ToUpperInvariant() + " class='x'|", null);
                Check("<script>let s = '<em|';</script>", null);
                Check("<textarea>literal <em|</textarea>", null);
                Check("<script>let s = '</scripture>';</script><em|", "</em>");
                Check("<p|Hello</P>", "");
                Check("<p|<!-- </p> -->", "</p>");
                Check("<p|>Hello</p>", "");
                Check("<div><div|</div>", "</div>");
                Check("<div><div|</div></div>", "");
                Check("<div|<div></div>", "</div>");
                Check("plain text|", null);
                Console.WriteLine("PASS  HTML tag pairing, attributes, raw text, void tags and existing closers");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
    }
}
