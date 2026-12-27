from PIL import Image,ImageDraw
for live in [False, True]:
 imgs=[]
 for n in (16,20,24,32,40,48,64,96,128,256):
  q=8; im=Image.new('RGBA',(n*q,n*q)); d=ImageDraw.Draw(im)
  bg='#EAECEF' if live else '#202227'; fg='#18191C' if live else '#F6F7F9'
  if n>=32 or live: d.rounded_rectangle((0,0,n*q-1,n*q-1),radius=n*q*.305,fill=bg)
  heights=[.29,.62,.44,.77,.32] if n<32 else [.19,.44,.30,.57,.22]
  gap=round(n*(.19 if n<32 else .144)); width=max(2,round(n*(.109 if n<32 else .087)))
  for i,t in enumerate(heights):
   x=round((n-width)/2)+gap*(i-2);h=max(2,round(n*t/2)*2);y=(n-h)//2
   d.rounded_rectangle((x*q,y*q,(x+width)*q-1,(y+h)*q-1),radius=width*q*.5,fill=fg)
  imgs.append(im.resize((n,n),Image.Resampling.LANCZOS))
 imgs[-1].save('live.ico' if live else 'rech.ico',sizes=[i.size for i in imgs],append_images=imgs[:-1])
