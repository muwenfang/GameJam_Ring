import os, wave, array
d = "Assets/Sound/音效"
rows=[]
for root,_,files in os.walk(d):
    for f in files:
        if not f.lower().endswith(".wav"): continue
        p=os.path.join(root,f)
        try:
            w=wave.open(p,"rb")
            n=w.getnframes(); ch=w.getnchannels(); sw=w.getsampwidth(); fr=w.getframerate()
            data=w.readframes(n); w.close()
            peak=0.0
            if sw==2:
                a=array.array('h'); a.frombytes(data); peak=(max(abs(x) for x in a) if a else 0)/32768.0
            elif sw==1:
                peak=(max(abs(b-128) for b in data) if data else 0)/128.0
            elif sw==4:
                a=array.array('i'); a.frombytes(data); peak=(max(abs(x) for x in a) if a else 0)/2147483648.0
            rows.append((peak, n/fr, fr, ch, sw*8, f))
        except Exception as e:
            rows.append((-1,0,0,0,0,f+" [ERR %s]"%e))
for r in sorted(rows):
    print("peak=%.3f  %5.2fs  %dHz  %dch  %2dbit  %s"%r)
