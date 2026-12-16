const {chromium}=require('playwright');
const assert=require('node:assert/strict'), fs=require('node:fs');
const [baseURL,uploads]=process.argv.slice(2);
const account='/Identity/Account/',cart='/Customer/Cart',max=2147483647;
async function main(){
 const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH});
 try {
  const page=await browser.newPage({baseURL,isMobile:true,hasTouch:true});
  page.setDefaultTimeout(5000);
  const go=async path=>assert.equal((await page.goto(path)).status(),200,path);
  const layout=async()=>{
   for(const width of [320,390,768]){
    await page.setViewportSize({width,height:800});
    const size=await page.evaluate(()=>document.documentElement.scrollWidth);
    assert.ok(size<=width+1,page.url()+' width '+width+' got '+size);
   }
  };
  const login=async role=>{
   await page.context().clearCookies();
   await go(account+'Login');
   await page.fill('#Input_Email',role+'@fastbite.local');
   await page.fill('#Input_Password','FastBite@123');
   await Promise.all([page.waitForNavigation(),page.locator('main form button').first().click()]);
   await page.waitForSelector('[title=Manage]',{state:'attached'});
  };
  const post=async(path,data,status=302)=>{
   const token=await page.locator('input[name=__RequestVerificationToken]').first().inputValue();
   const body={...data,__RequestVerificationToken:token};
   const r=await page.request.post(path,{[data.image?'multipart':'form']:body,maxRedirects:0});
   assert.equal(r.status(),status,path+' '+(await r.text()).slice(0,120));
   return r.headers().location;
  };
  await go('/');await layout();
  await page.click('footer a[href$=Privacy]');await layout();
  assert.equal(await page.innerText('h1'),'Privacy');
  console.log('PASS public privacy page and footer');
  const legacyAdd='/Customer/CartItem/AddToCart/1';
  await go(legacyAdd);
  const challenge=new URL(page.url());
  assert.equal(challenge.pathname,account+'Login');
  assert.equal(challenge.searchParams.get('ReturnUrl'),legacyAdd);
  console.log('PASS legacy add-to-cart requires login and preserves return URL');
  await go('/Customer/Home/Details/1');
  await page.fill('#Count','7');
  const submit=()=>Promise.all([page.waitForNavigation(),page.locator('main form button').first().click()]);
  await submit();
  assert.equal(new URL(page.url()).pathname,account+'Login');
  assert.ok(!page.url().includes('__RequestVerificationToken'));
  await page.fill('#Input_Email','customer@fastbite.local');
  await page.fill('#Input_Password','FastBite@123');
  await submit();
  assert.equal(new URL(page.url()).pathname,'/Customer/Home/Details/1');
  await page.reload();
  assert.equal(await page.inputValue('#Count'),'7');
  assert.equal(await page.locator('a[href="/Customer/Cart/PlaceOrder"]').first().textContent(),'Cart(0)');
  assert.equal(await page.locator('main form').first().getAttribute('method'),'post');
  console.log('PASS guest returns to selected item and quantity without cart mutation');
  await login('owner');
  const image={name:'dish.png',mimeType:'image/png',buffer:Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=','base64')};
  const shared='a'.repeat(32)+'.png';
  const files=()=>fs.readdirSync(uploads).filter(x=>x!==shared);
  await go('/Admin/Restaurant');await layout();
  for(const [name,data,id] of [['Restaurant',{Name:'Test Bistro',Address:'Main Street'},3],
    ['MenuItem',{Name:'Plain',Price:'25',CategoryId:'1',SubCategoryId:'1',RestaurantId:'1',IsAvailable:'true'},4]]){
   const url='/Admin/'+name;
   await post(url+'/Save',{...data,image});
   const old=files()[0];assert.ok(old);
   if(name==='MenuItem'){await go('/Customer/Home/Details/4');assert.match(await page.innerText('main'),/Plain/);}
   await post(url+'/Save',{...data,Id:String(id),image});
   assert.equal(files().length,1);assert.notEqual(files()[0],old);
   await post(url+'/Delete',{id});assert.deepEqual(files(),[]);
   console.log('PASS '+name+' create, replace, delete uploads without description');
  }
  await post('/Admin/Restaurant/Save',{Id:'1',Name:'Spice Kitchen',Address:'Delhi',image});
  assert.ok(fs.existsSync(uploads+'/'+shared));
  console.log('PASS shared image retained');
  await login('admin');await go('/Admin/Offer');
  const coupon=' winter + sale & # 2026 ! ';
  for(const Code of ['x',coupon,'  ']){
   await post('/Admin/Offer/Save',{Code,Value:100,IsPercentage:'false',MinimumInPaise:0,IsActive:'true'},Code.trim()?302:200);
  }
  await login('customer');
  for(const [name,title] of Object.entries({Index:'My profile',Email:'Change email',ChangePassword:'Change password',SetPassword:'Change password',ExternalLogins:'External logins',PersonalData:'Personal data',DownloadPersonalData:'Download personal data',DeletePersonalData:'Delete personal data',TwoFactorAuthentication:'Two-step login',EnableAuthenticator:'Enable authenticator',Disable2fa:'Disable two-step login',ResetAuthenticator:'Reset authenticator',GenerateRecoveryCodes:'Generate recovery codes',ShowRecoveryCodes:'Recovery codes'})){
   await go(account+'Manage/'+name);assert.equal(await page.innerText('h1'),title,name);await layout();
   if(name==='DownloadPersonalData')assert.equal(await page.locator('form[action$=DeletePersonalData]').count(),0);
  }
  await post(account+'Manage/Index',{'Input.PhoneNumber':'9998887776'});
  await go(account+'Manage/Index');assert.match(await page.innerText('main'),/9998887776/);
  await post(account+'Manage/ChangePassword',{'Input.OldPassword':'FastBite@123',
    'Input.NewPassword':'NewDemo@123','Input.ConfirmPassword':'mismatch'},200);
  await post(account+'Manage/ChangePassword',{'Input.OldPassword':'FastBite@123',
    'Input.NewPassword':'NewDemo@123','Input.ConfirmPassword':'NewDemo@123'});
  console.log('PASS 14 legacy account pages and profile/password submissions');
  for(const path of ['/Customer/Home/Menu/1','/Customer/Home/Details/1']){await go(path);await layout();}
  await Promise.all(Array.from({length:6},()=>post(cart+'/Add',{id:1,quantity:1})));
  await go(cart);
  const qty=()=>page.inputValue('input[type=number][name=quantity]');
  assert.equal(await qty(),'6');
  const id=await page.inputValue('form[action$="/Update"] input[name=id]');
  await Promise.all(['add','add','minus','minus'].map(operation=>post(cart+'/Change',{id,operation})));
  await go(cart);assert.equal(await qty(),'6');
  console.log('PASS simultaneous cart additions and quantity adjustments');
  await post(cart+'/Add',{id:1,quantity:max+1},400);
  await post(cart+'/Add',{id:1,quantity:max-6});
  await post(cart+'/Add',{id:1,quantity:1});
  await go(cart);assert.equal(await qty(),String(max));
  assert.equal(await page.innerText('#Total'),String(max*249));await layout();
  console.log('PASS maximum quantity, overflow rejection and line arithmetic');
  await post(cart+'/Coupon',{offercode:coupon,operation:'apply'});
  await go(cart);assert.equal(await page.innerText('#Total'),String(max*249-1));
  await page.click('a[href*="Checkout?"]');await layout();
  assert.equal(await page.inputValue('#Coupon'),coupon.trim().toUpperCase());
  console.log('PASS short, blank and long special-character coupon rules');
  const checkoutKey=await page.inputValue('#CheckoutKey');
  const urls=await Promise.all([1,2].map(()=>post(cart+'/PlaceOrder',{checkoutKey,coupon})));
  assert.equal(urls[0],urls[1]);assert.match(urls[0],/Order\/Details/);
  await go(urls[0]);await layout();
  assert.ok((await page.innerText('main')).includes(String(max*249-1)));
  console.log('PASS simultaneous checkout and mobile layouts at 320, 390, 768');
 } finally {await browser.close();}
}
main().catch(e=>{console.error(e);process.exitCode=1;});
