# Builds app.res (icon and administrator manifest).
import struct
def entry(t,n,d):
    head=struct.pack('<HHHHIHHII',0xFFFF,t,0xFFFF,n,0,0x30 if d else 0,0x409 if d else 0,0,0)
    return struct.pack('<II',len(d),8+len(head))+head+d+b'\0'*(-len(d)%4)
ico=open('app.ico','rb').read()
count=struct.unpack_from('<H',ico,4)[0]
res=entry(0,0,b'')
group=struct.pack('<HHH',0,1,count)
for i in range(count):
    w,h,c,r,planes,bits,size,off=struct.unpack_from('<BBBBHHII',ico,6+16*i)
    res+=entry(3,i+1,ico[off:off+size])
    group+=struct.pack('<BBBBHHIH',w,h,c,r,planes,bits,size,i+1)
res+=entry(14,32512,group)+entry(24,1,open('app.manifest','rb').read())
open('app.res','wb').write(res)
