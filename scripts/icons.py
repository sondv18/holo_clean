# Cat cac bo icon thanh PNG vuong trong suot + app.ico.
#   python scripts/icons.py <bo1.webp> <bo2.webp> <bo3.webp> <bo4.webp> <bo5.png> <bo6.png> [xem-truoc.png]
# Ghi - thay cho bo nao khong can cat lai (giu nguyen icon cua bo do).
# Toa do o theo kich thuoc ghi canh ten bo, tu co gian theo anh that.
import sys, os
from PIL import Image
root=os.path.join(os.path.dirname(os.path.abspath(__file__)),'..')
SETS=[((1536,1024),{'ai':(780,715,1110,1000),'tools':(440,715,725,1000),'eco':(1140,715,1500,1000)}),
 ((1774,887),{'app':(60,40,510,490),'junk':(530,50,910,460),'disk':(930,70,1330,460),'dup':(1350,70,1740,460),
   'large':(385,525,660,850),'old':(680,515,1010,850),'dev':(1025,535,1415,845),'startup':(1416,520,1760,860)}),
 ((1536,1024),{'n-home':(40,100,225,285),'n-junk':(235,100,400,285),'n-disk':(410,100,580,285),'n-dup':(585,100,768,285),'n-large':(770,100,935,285),
   'n-old':(940,100,1120,285),'n-dev':(1122,100,1308,285),'n-apps':(1310,100,1480,285),'apps':(1310,100,1480,285),'n-startup':(40,335,215,505),'n-settings':(225,335,405,505),
   'drive':(1125,335,1315,500),'folder':(1320,335,1500,500),'hero':(40,540,280,715),'check':(285,540,450,715),'broom':(455,540,630,720),
   'crown':(845,545,1030,700),'n-more':(1050,550,1205,700)}),
 ((1774,887),{'empty':(90,50,550,425),'history':(650,30,1090,440),'browser':(1220,25,1670,445),
   'lock':(110,440,520,860),'warn':(630,460,1095,855),'open':(1185,465,1665,860)}),
 ((1774,887),{'scan':(60,50,470,385),'clock':(495,75,785,365),'file':(815,75,1065,355),'data':(1105,75,1360,360),'refresh':(1055,398,1268,600)}),
 ((1774,887),{'dupdone':(50,30,385,315),'lens':(775,695,940,860),'leaf':(1118,75,1310,285),'sliders':(960,700,1135,862),'k-image':(40,325,232,524),'k-video':(248,325,430,524),'k-audio':(442,325,620,524),
   'k-word':(632,325,810,524),'k-ppt':(823,325,1005,524),'k-excel':(1013,325,1190,524),'k-doc':(1196,325,1372,524),'k-zip':(1376,325,1550,524)})]
out=[]
for path,(base,boxes) in zip(sys.argv[1:7],SETS):
    if path=='-': continue
    im=Image.open(path).convert('RGBA'); k=im.width/base[0]; print(im.size, im.getextrema()[3])
    for n,b in boxes.items():
        t=im.crop([round(v*k) for v in b])
        a=t.getchannel('A').point(lambda v:0 if v<24 else v); t.putalpha(a)
        t=t.crop(a.point(lambda v:255 if v>90 else 0).getbbox())
        if n not in ('hero','scan','dupdone'):
            s=max(t.size); q=Image.new('RGBA',(s,s)); q.paste(t,((s-t.width)//2,(s-t.height)//2)); t=q
        z=256 if n=='app' else 480 if n in ('hero','scan','dupdone') else 96 if n.startswith('n-') or n.startswith('k-') or n in ('lock','warn','open','browser','clock','file','data','refresh','leaf','sliders') else 160
        t.thumbnail((z,z),Image.LANCZOS); t.save(os.path.join(root,'web/icons',n+'.png'),optimize=True); out.append((n,t))
        if n=='app': t.save(os.path.join(root,'assets/app.ico'),sizes=[(s,s) for s in (16,20,24,32,40,48,64,128,256)])
if len(sys.argv)>7:
    sh=Image.new('RGBA',(7*170,5*170),(30,41,59,255))
    for i,(n,t) in enumerate(out): t=t.copy(); t.thumbnail((160,160)); sh.paste(t,(i%7*170+5,i//7*170+5),t)
    sh.save(sys.argv[7])
