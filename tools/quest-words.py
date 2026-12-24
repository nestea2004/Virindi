"""Builds the word lists Virindi's quest log uses to read run-together quest flags.

Usage: python tools/quest-words.py <the data package's data folder> <Virindi's user folder>
  e.g. python tools/quest-words.py "%USERPROFILE%/Downloads/ACC-2026-Data-and-RAG/ACC-2026-Data-and-RAG/data"
                                   "%APPDATA%/Godot/app_userdata/Virindi"

Writes quest-words.txt (word counts from the package's claims and names) and quest-names.txt
(its quest names). The package is the player's own: none of it ships with Virindi.
"""
import json,re,sys,os,collections,io
sys.stdout=io.TextIOWrapper(sys.stdout.buffer,encoding='utf-8')
D=sys.argv[1]; OUT=sys.argv[2]
E=os.path.join(D,'entities')
cnt=collections.Counter(); case={}
def add(text,weight=1):
    for w in re.findall(r"[A-Za-z][A-Za-z']*",text):
        k=w.replace("'","").lower()
        if len(k)<1: continue
        cnt[k]+=weight
        if w[0].isupper() and k not in case: case[k]=w.replace("'","'")
with open(os.path.join(D,'claims.jsonl'),encoding='utf-8') as f:
    for line in f: add(json.loads(line)['statement'])
names=[]
for t in ['quest','npc','location','dungeon','creature','town','item']:
    for r in json.load(open(os.path.join(E,t+'.json'),encoding='utf-8')):
        n=re.sub(r'^\d\d/\d\d/\d\d\s*-\s*','',r['name']).strip()
        add(n,5)
        if t=='quest': names.append(re.sub(r'\s*\(quest\)$','',n,flags=re.I))
# Rare long words that are only run-together common words (raw flag names quoted in the text,
# "nexuscrawlstarted") would keep flags from splitting: leave them out.
def splits(w):
    n=len(w); ok=[True]+[False]*n
    for j in range(1,n+1):
        for i in range(max(0,j-20),j-2):
            if ok[i] and cnt.get(w[i:j],0)>=15 and w[i:j]!=w: ok[j]=True; break
    return ok[n]
for k in [k for k,c in cnt.items() if c<=5 and len(k)>=8]:
    if splits(k): del cnt[k]
os.makedirs(OUT,exist_ok=True)
with open(os.path.join(OUT,'quest-words.txt'),'w',encoding='utf-8') as f:
    f.write('# Word counts for reading run-together quest flags. Built from the ACC 2026 data package.\n')
    for k,c in cnt.most_common():
        if c<2 and len(k)<4: continue
        f.write(f"{case.get(k,k)}\t{c}\n")
with open(os.path.join(OUT,'quest-names.txt'),'w',encoding='utf-8') as f:
    f.write('# Quest names. Built from the ACC 2026 data package.\n')
    for n in sorted(set(names),key=str.lower): f.write(n+'\n')
print(len(cnt),'words',len(set(names)),'quests')
