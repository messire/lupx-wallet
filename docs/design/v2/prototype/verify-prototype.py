from playwright.sync_api import sync_playwright
from pathlib import Path
p=Path(__file__).resolve().parent; s=p/'screenshots'; s.mkdir(exist_ok=True)
def load(pg, theme='indigo-glass'):
 html=(p/'index.html').read_text().replace('<link rel="stylesheet" href="tokens.css">','<style>'+ (p/'tokens.css').read_text()+'</style>').replace('<link rel="stylesheet" href="style.css">','<style>'+ (p/'style.css').read_text()+'</style>').replace('<script src="app.js" defer></script>','').replace('</body>','<script>'+ (p/'app.js').read_text()+'</script></body>')
 pg.set_content(html); pg.locator('#theme-select').select_option(theme)
with sync_playwright() as pw:
 b=pw.chromium.launch(args=['--no-sandbox'])
 for theme in ['indigo-glass','premium-fintech']:
  for name,w,h in [('desktop',1440,1000),('mobile',390,844)]:
   pg=b.new_page(viewport={'width':w,'height':h},device_scale_factor=1)
   errors=[];pg.on('pageerror',lambda e:errors.append(str(e)))
   load(pg,theme);pg.locator('#payments .row').first.wait_for();pg.screenshot(path=str(s/f'{theme}-{name}.png'),full_page=True,animations='disabled')
   assert pg.evaluate('document.documentElement.scrollWidth <= innerWidth'), (theme,name,'overflow')
   assert not errors,errors
   pg.locator('#add').click();assert pg.locator('#preview-dialog').evaluate('(e)=>e.open');pg.keyboard.press('Escape');assert not pg.locator('#preview-dialog').evaluate('(e)=>e.open')
   pg.locator('#theme-select').select_option('premium-fintech' if theme=='indigo-glass' else 'indigo-glass');assert pg.locator('html').get_attribute('data-theme')!=theme
   pg.close()
 for w in [320,360,768,1024,1100,1920]:
  pg=b.new_page(viewport={'width':w,'height':900});load(pg);assert pg.evaluate('document.documentElement.scrollWidth <= innerWidth'),(w,pg.evaluate('document.documentElement.scrollWidth'));pg.close()
 b.close()
print('PASS: four screenshots; theme switch, dialog Escape, no page errors, no horizontal overflow at 320/360/390/768/1024/1100/1440/1920.')
