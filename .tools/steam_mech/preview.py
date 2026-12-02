import os,sys
ROOT=os.path.abspath(os.path.join(os.path.dirname(__file__),"..",".."))
sys.path.insert(0,os.path.join(ROOT,".tools","elf_ranger"))
import png_io as P
D=os.path.join(ROOT,"Assets","Resources","SteamMechanic")
groups=["Idle","Attack","Dodge","Jump","Id","Ego","Superego"]
W=H=512; COLS=4; F=0.6
cw=ch=int(512*F)
sheet=P.new_canvas(cw*COLS,ch*len(groups),(38,40,48,255))
for r,g in enumerate(groups):
    for c in range(COLS):
        p=os.path.join(D,"SteamMechanic_%s_%02d.png"%(g,c))
        if not os.path.exists(p): continue
        w,h,buf=P.decode(p)
        sw,sh,sb=P.scale_nearest(w,h,buf,F)
        P.blit(cw*COLS,ch*len(groups),sheet,sw,sh,sb,c*cw+(cw-sw)//2,r*ch+(ch-sh))
P.encode(os.path.join(ROOT,".tools","steam_mech","preview.png"),cw*COLS,ch*len(groups),sheet)
print("ok")
