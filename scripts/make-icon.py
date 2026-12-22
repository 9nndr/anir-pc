from PIL import Image, ImageDraw
im = Image.new('RGBA',(1024,1024))
d = ImageDraw.Draw(im)
d.rounded_rectangle((28,28,996,996), radius=222,fill='#192a26')
d.rounded_rectangle((76,76,948,948), radius=178,outline='#50695d',width=16)
d.polygon([(202,746),(401,276),(506,276),(683,746),(565,746),(526,629),(373,629),(328,746)],fill='#f5f4ef')
d.polygon([(407,534),(493,534),(453,407)],fill='#192a26')
for y,w in [(348,133),(494,174),(640,107)]:
    d.rounded_rectangle((603,y,603+w,y+34),radius=17,fill='#a6d3b9')
im=im.resize((256,256),Image.Resampling.LANCZOS)
im.save('src/anir.ico', sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
