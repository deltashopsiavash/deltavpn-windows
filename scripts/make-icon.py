"""Render the exact Android Delta vector into a multi-resolution Windows ICO."""
from pathlib import Path
import re
from PIL import Image, ImageDraw
import aggdraw

SIZE=768
S=SIZE/108
def mask(path):
    out=Image.new("L",(SIZE,SIZE),0)
    d=aggdraw.Draw(out)
    p=aggdraw.Path()
    tokens=re.findall(r"[MLCQZ]|-?\d+(?:\.\d+)?",path)
    i=0; x=y=0
    while i<len(tokens):
        op=tokens[i];i+=1
        count={"M":2,"L":2,"C":6,"Q":4,"Z":0}[op]
        a=[float(v)*S for v in tokens[i:i+count]];i+=count
        if op=="M":p.moveto(*a);x,y=a
        elif op=="L":p.lineto(*a);x,y=a
        elif op=="C":p.curveto(*a);x,y=a[-2:]
        elif op=="Q":
            qx,qy,ex,ey=a
            p.curveto(x+2*(qx-x)/3,y+2*(qy-y)/3,ex+2*(qx-ex)/3,ey+2*(qy-ey)/3,ex,ey);x,y=ex,ey
        elif op=="Z":p.close()
    d.path(p,aggdraw.Brush(255));d.flush()
    return out

base=Image.new("RGBA",(SIZE,SIZE),(0,0,0,0))
ImageDraw.Draw(base).ellipse((4,4,SIZE-5,SIZE-5),fill="white")
gradient=Image.new("RGBA",(SIZE,SIZE))
pixels=gradient.load()
for y in range(SIZE):
    for x in range(SIZE):
        t=max(0,min(1,((x/S-21)*66+(y/S-45)*12)/(66**2+12**2)))
        v=round(133+(24-133)*t)
        pixels[x,y]=(v,v,v,255)
base.paste(gradient,(0,0),mask("M54.86,30.06 L65.52,30.06 C77,30.06 86.92,39.6 86.92,52.11 C86.92,67.5 73.7,77.86 58.22,77.86 L39.61,77.86 Q39,77.86 39.2,76.87 L42.15,68.18 Q42.3,67.36 41.66,67.36 L28.46,67.36 Q28,67.36 28.13,66.63 L30.51,58.18 Q30.6,57.77 30.1,57.77 L21.08,57.69 Q20.8,57.6 21,57.28 L23.62,48.51 Q23.8,48.01 24.03,48.01 L33.46,47.93 Q33.9,47.9 33.95,47.44 L35.92,41.62 L42.73,41.54 Q43,41.54 42.89,42.03 L41,47.77 L34.12,47.77 Q33.8,47.77 33.63,48.1 L30.84,56.95 Q30.5,57.85 31.33,57.85 L56.34,57.85 L53.55,66.95 Q53.4,67.36 53.88,67.36 C67.5,67.36 76.34,61.2 76.34,52.69 C76.34,45.9 70.1,40.23 63.47,40.23 Q62.3,40.23 61.91,40.96 L59.7,47.77 L48.88,47.85 Q48.6,47.85 48.79,47.28 L54.12,30.63 Q54.4,30.06 54.86,30.06Z"))
base.paste((232,121,40,255),(0,0),mask("M65.6,49.49 C71.5,49.49 71.1,57.69 63.55,57.69 Q63.1,57.69 63.4,56.8 L65.03,49.98 Q65.15,49.49 65.6,49.49Z"))
dest=Path(__file__).resolve().parents[1]/"src/DeltaVPN/DeltaVPN.ico"
base.resize((256,256),Image.Resampling.LANCZOS).save(dest,format="ICO",sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
print("DELTA_ICON_OK")
