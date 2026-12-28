using System.Text.RegularExpressions;

namespace WordStudyDesktop;
static class MeaningText
{
    static readonly Regex Option=new(@"^(adjective|adverb|preposition|pronoun|conjunction|interjection|determiner|numeral|article|auxiliary|noun|verb|adj|adv|prep|pron|conj|interj|det|num|art|aux|modal|vt|vi|n|v|a)\.?[）)；;，,、：:\s]*[\u4e00-\u9fff（(]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool IsOption(string text)=>Option.IsMatch(text.Trim());
    internal static (int Feedback,bool Selected) ReadFeedback(string text,IEnumerable<string> siblingNames){
        if(!IsOption(text))return (0,false);
        int feedback=0;bool selected=false;
        foreach(string name in siblingNames){
            if(name=="\ue69b")feedback=1;
            else if(name=="\ue605")feedback=-1;
            else if(name=="\ue6bd")selected=true;
        }
        return (feedback,selected);
    }
}
