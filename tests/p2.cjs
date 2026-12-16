const { chromium }=require('playwright');
const assert=require('node:assert/strict');
const {createHmac}=require('node:crypto');
const fs=require('node:fs');
const baseURL=process.argv[2];
assert.match(baseURL,/^http:\/\/127\.0\.0\.1:\d+$/);

// Independent time-based test authenticator, only for the disposable local fixture.
function totp(key){
  const bits=[...key.toUpperCase()].map(c=>'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(c).toString(2).padStart(5,'0')).join('');
  const bytes=Buffer.from(bits.match(/.{8}/g).map(b=>parseInt(b,2)));
  const counter=Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now()/30000)));
  const mac=createHmac('sha1',bytes).update(counter).digest();
  return String((mac.readUInt32BE(mac[19]&15)&0x7fffffff)%1000000).padStart(6,'0');
}
async function main(){
  const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH});
  try {
    const p=await browser.newPage({baseURL});
    p.setDefaultTimeout(6000);
    const go=action=>p.goto('/Identity/Account/'+action);
    const password='FastBite@123';
    const text=async s=>assert.ok((await p.innerText('main')).includes(s),s);
    const form=action=>p.locator('form[action$="/'+action+'"]');
    const send=async (action,values={password})=>{
      const f=form(action);
      for(const [name,value] of Object.entries(values)) await f.locator('[name="'+name+'"]').fill(value);
      await Promise.all([p.waitForNavigation(),f.locator('button').click()]);
    };
    const login=async (name='customer')=>{
      await go('Login');
      await p.fill('#Input_Email',name+'@fastbite.local');
      await p.fill('#Input_Password',password);
      await Promise.all([p.waitForNavigation(),p.locator('main form').first().locator('button').click()]);
    };
    const logout=()=>send('Logout',{});
    const verify=async (code,recovery=false)=>{
      if(recovery) await p.check('[name=recovery]');
      await send('LoginWith2fa',{code});
    };
    const github=async()=>{await go('Login');await send('GitHub',{});};
    const legacyPost=async(action,fields)=>{
      const token=await p.locator('input[name=__RequestVerificationToken]').first().inputValue();
      return p.request.post('/Identity/Account/'+action,{form:{__RequestVerificationToken:token,...fields}});
    };
    await go('Login');
    assert.equal((await legacyPost('ExternalLogin',{provider:'Unknown'})).status(),400);
    await go('ExternalLogin?handler=Callback');await text('GitHub sign-in failed');
    await go('Login');
    const legacyLogin=async (returnUrl='')=>{
      await form('GitHub').evaluate((f,url)=>{
        f.action='/Identity/Account/ExternalLogin';
        f.elements.returnUrl.value=url;
        const button=f.querySelector('button');
        button.name='provider';button.value='GitHub';
      },returnUrl);
      await send('ExternalLogin',{});
    };
    await legacyLogin();
    assert.match(p.url(),/ExternalRegister$/);
    await go('ExternalRegister');
    const incomplete=await legacyPost('ExternalLogin?handler=Confirmation',{'Input.Email':'pending@example.invalid'});
    assert.match(await incomplete.text(),/validation-summary-errors/);
    console.log('PASS legacy provider allowlist, callback guard and incomplete registration');
    await github(); await text('GitHub sign-in failed');
    await login();await go('Manage');await send('LinkGitHub');await text('GitHub linked');
    await logout(); await github(); await go('Manage');await text('customer@fastbite.local');
    console.log('PASS GitHub OAuth link, PKCE sign-in and unknown login refusal');
    await go('TwoFactorAuthentication');await send('SetupAuthenticator');
    const key=await p.innerText('main code');
    const qr=p.locator('img[alt="FastBite authenticator QR code"]');
    assert.match(await qr.getAttribute('src'),/^data:image\/png;base64,/);
    assert.ok(await qr.evaluate(img=>img.complete&&img.naturalWidth>0));
    if(process.env.CHECK_QR){
      const {pixels,n}=await qr.evaluate(img=>{
        const canvas=document.createElement('canvas');
        const n=canvas.width=canvas.height=img.naturalWidth;
        const ctx=canvas.getContext('2d');
        ctx.drawImage(img,0,0);
        return {pixels:Array.from(ctx.getImageData(0,0,n,n).data),n};
      });
      const decoded=require('jsqr')(new Uint8ClampedArray(pixels),n,n);
      assert.ok(decoded);
      const uri=new URL(decoded.data);
      assert.ok(uri.protocol==='otpauth:' && uri.host==='totp' && uri.searchParams.get('secret')===key &&
        uri.searchParams.get('issuer')==='FastBite' && decodeURIComponent(uri.pathname)==='/FastBite:customer@fastbite.local');
      console.log('PASS offline QR decoding matches manual authenticator and account');
    }
    await send('EnableAuthenticator',{code:totp(key)});
    const codes=await p.locator('main code').allTextContents();
    assert.equal(new Set(codes).size,10);
    await logout();await login();await text('Verify sign-in');
    await verify('invalid');await text('Invalid code');
    await verify(totp(key));await go('Manage');await text('customer@fastbite.local');
    console.log('PASS authenticator setup, invalid code rejection and two-step login');
    const legacyFactor=async(action,fields)=>{
      const token=await form('LoginWith2fa').locator('input[name=__RequestVerificationToken]').inputValue();
      const result=await p.request.post('/Identity/Account/'+action,{form:{__RequestVerificationToken:token,...fields}});
      assert.equal(result.status(),200);
      await go('Manage');await text('customer@fastbite.local');
    };
    await logout();await login();
    await legacyFactor('LoginWith2fa',{'Input.TwoFactorCode':totp(key),'Input.RememberMachine':'false'});
    console.log('PASS original Input.TwoFactorCode login');
    await logout();await login();await p.check('[name=rememberMachine]');await verify(totp(key));
    await logout();await login();await go('TwoFactorAuthentication');await text('This browser is trusted');
    console.log('PASS trusted browser skips repeat authenticator challenge');
    await send('ForgetBrowser',{});await text('This browser is not trusted');
    await logout();await github();await text('Verify sign-in');
    console.log('PASS forgotten browser requires second factor again');
    await verify(codes[0],true);await go('TwoFactorAuthentication');await text('9 recovery codes');
    await logout();await login();await verify(codes[0],true);await text('Invalid code');
    await legacyFactor('LoginWithRecoveryCode',{'Input.RecoveryCode':codes[1]});
    console.log('PASS original Input.RecoveryCode login');
    await go('TwoFactorAuthentication');await send('GenerateRecoveryCodes');
    const fresh=await p.locator('main code').allTextContents();
    assert.equal(fresh.length,10);
    await logout();await login();await verify(codes[2],true);await text('Invalid code');
    await verify(fresh[0],true);await go('Manage');await send('UnlinkGitHub');await text('GitHub disconnected');
    console.log('PASS external second factor, single-use recovery and replacement');
    await go('Manage/ResetAuthenticator');
    await send('ResetAuthenticator',{password:'wrong'});await text('Password check failed');
    await go('Manage/ResetAuthenticator');await send('ResetAuthenticator');
    assert.match(await (await legacyPost('Manage/EnableAuthenticator',{'Input.Code':'invalid'})).text(),/previous authenticator is still active/);
    await logout();await login();await verify(totp(key));
    await go('Manage/ResetAuthenticator');
    const reset=await legacyPost('Manage/ResetAuthenticator',{'Input.Password':password});
    const replacement=(await reset.text()).match(/<code[^>]*>([A-Z2-7]+)<\/code>/)[1];
    assert.notEqual(replacement,key);
    const paired=await legacyPost('Manage/EnableAuthenticator',{'Input.Code':totp(replacement)});
    assert.equal(((await paired.text()).match(/<code[ >]/g)||[]).length,10);
    await logout();await login();await verify(fresh[1],true);await text('Invalid code');
    await verify(totp(replacement));await go('Manage');await text('customer@fastbite.local');
    console.log('PASS password-protected reset, rollback, replacement and recovery code rotation');
    await go('TwoFactorAuthentication');await send('Disable2fa');await text('disabled');
    await logout();await github();await text('GitHub sign-in failed');await login();
    await go('PersonalData');await send('DownloadPersonalData',{password:'wrong'});await text('Password check failed');
    const exportForm=form('DownloadPersonalData');
    await exportForm.locator('input[name=password]').fill(password);
    const [download]=await Promise.all([p.waitForEvent('download'),exportForm.locator('button').click()]);
    const file=fs.readFileSync(await download.path(),'utf8');
    const data=JSON.parse(file);
    assert.equal(data.Email,'customer@fastbite.local');assert.equal(data.Orders.length,2);
    assert.equal(data.Cart[0].Quantity,2);
    assert.ok(!/PasswordHash|SecurityStamp|CheckoutKey|AuthenticatorKey/.test(file));
    console.log('PASS disconnect, disable and scoped JSON download');
    const deletion={password,confirmation:'DELETE'};
    await send('DeletePersonalData',deletion);await text('Resolve restaurant ownership');
    await logout();await login('owner');await go('PersonalData');
    await send('DeletePersonalData',deletion);await text('Resolve restaurant ownership');
    await p.goto('/Customer/Order/Manage');await p.getByText('Cancel Order',{exact:true}).click();
    await logout();await login();await go('PersonalData');
    await send('DeletePersonalData',{...deletion,password:'wrong'});await text('Password check failed');
    await send('DeletePersonalData',deletion);
    await login();await text('Invalid email or password');
    console.log('PASS active order, owner and password guards and permanent deletion');
    await go('Register');await send('RegisterGitHub',{});
    const profile={Name:'GitHub test',PhoneNumber:'9876543210',Address:'Test street'};
    await send('ExternalRegister',{...profile,Email:'admin@fastbite.local'});await text('already taken');
    await send('ExternalRegister',{...profile,Email:'external@fastbite.local'});await text('Set local password');
    assert.equal((await p.goto('/Admin/Category')).status(),403);
    await logout();await github();await go('Manage');await text('external@fastbite.local');
    console.log('PASS GitHub customer registration, duplicate refusal and direct login');
    await go('PersonalData');
    const alternate=process.argv[3];
    fs.writeFileSync(alternate,'1');
    await send('VerifyDataGitHub',{});await text('Verify the linked GitHub account');
    assert.equal(await form('DeletePersonalData').count(),0);
    fs.unlinkSync(alternate);
    await send('VerifyDataGitHub',{});await text('GitHub verified');
    const [personal]=await Promise.all([p.waitForEvent('download'),form('DownloadPersonalData').locator('button').click()]);
    assert.equal(JSON.parse(fs.readFileSync(await personal.path(),'utf8')).Email,'external@fastbite.local');
    await send('DeletePersonalData',{confirmation:'DELETE'});await text('Verify your linked GitHub account first');
    console.log('PASS GitHub mismatch refused and download verification cannot be reused');
    await send('VerifyDataGitHub',{});await send('DeletePersonalData',{confirmation:'DELETE'});
    await github();await text('GitHub sign-in failed');
    console.log('PASS passwordless GitHub account deletion after fresh verification');
    await go('Register');await send('RegisterGitHub',{});
    await send('ExternalRegister',{...profile,Email:'external@fastbite.local'});
    await go('SetPassword');await send('SetPassword',{NewPassword:password,ConfirmPassword:password});
    await text('Local password set');
    await logout();await login('external');await go('Manage');await text('external@fastbite.local');
    console.log('PASS local password added to GitHub account');
    await logout();await go('Login');
    await legacyLogin('/Identity/Account/Manage');
    await text('external@fastbite.local');
    console.log('PASS original external login POST and callback for a linked account');
    await logout();fs.writeFileSync(alternate,'1');
    try {
      await go('Login');await legacyLogin();
      const completed=await legacyPost('ExternalLogin?handler=Confirmation',{
        'Input.Email':'legacy-external@example.invalid','Input.Name':'Legacy account',
        'Input.Address':'Demo street','Input.PhoneNumber':'9988776655'});
      assert.equal(completed.status(),200);
      await go('Manage');await text('legacy-external@example.invalid');
      assert.equal((await p.goto('/Admin/Category')).status(),403);
      console.log('PASS original external confirmation creates only a customer account');
    } finally {fs.unlinkSync(alternate);}
  } finally {await browser.close();}
}
main().catch(e=>{console.error(e.message.split('?')[0],e.stack.split('\n').filter(l=>l.includes('p2.cjs:')).join('\n'));process.exitCode=1;});
