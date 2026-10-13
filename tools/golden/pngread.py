"""A minimal PNG reader (8-bit RGB/RGBA, non-interlaced) for the golden tools: no dependencies."""
import zlib,struct
def load(path):
    data=open(path,'rb').read(); pos=8; idat=b''; w=h=0
    while pos<len(data):
        ln,=struct.unpack('>I',data[pos:pos+4]); typ=data[pos+4:pos+8]; body=data[pos+8:pos+8+ln]; pos+=12+ln
        if typ==b'IHDR': w,h,bd,ct=struct.unpack('>IIBB',body[:10])
        elif typ==b'IDAT': idat+=body
    bpp={2:3,6:4}[ct]; raw=zlib.decompress(idat); stride=w*bpp; prev=bytearray(stride); rows=[]; i=0
    for y in range(h):
        f=raw[i]; i+=1; cur=bytearray(raw[i:i+stride]); i+=stride
        for x in range(stride):
            a=cur[x-bpp] if x>=bpp else 0; b=prev[x]; c=prev[x-bpp] if x>=bpp else 0
            if f==1: cur[x]=(cur[x]+a)&255
            elif f==2: cur[x]=(cur[x]+b)&255
            elif f==3: cur[x]=(cur[x]+(a+b)//2)&255
            elif f==4:
                p=a+b-c; pa,pb,pc=abs(p-a),abs(p-b),abs(p-c)
                cur[x]=(cur[x]+(a if pa<=pb and pa<=pc else b if pb<=pc else c))&255
        rows.append(bytes(cur)); prev=cur
    return w,h,lambda x,y: tuple(rows[y][x*bpp:x*bpp+3])
