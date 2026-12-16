const {chromium}=require('playwright');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const [baseURL,inbox]=process.argv.slice(2);
assert.match(baseURL,/^http:\/\/127\.0\.0\.1:\d+$/);
const links=()=>fs.readFileSync(inbox,'utf8').split('\n').filter(Boolean)
    .map(url=>url.replace('http://localhost:5080',baseURL));
async function main(){
  const browser=await chromium.launch({executablePath:process.env.CHROMIUM_PATH});
  try {
    const p=await browser.newPage({baseURL});
    p.setDefaultTimeout(8000);
    p.on('response', r=>{if(r.status()>=400) console.error(r.status(),new URL(r.url()).pathname);});
    const go=name=>p.goto('/Identity/Account/'+name);
    const submit=async fields=>{
      for(const [id,value] of Object.entries(fields)) await p.fill('#'+id,value);
      await Promise.all([p.waitForNavigation(),p.locator('main form button').first().click()]);
    };
    const has=async text=>assert.ok((await p.innerText('main')).includes(text),text);
    const email='test@example.invalid',original='FirstPass@123',changed='SecondPass@123',reset='ResetPass@123';
    const login=async password=>{
      await go('Login'); await submit({Input_Email:email,Input_Password:password});
    };
    const forgot=async address=>{await go('ForgotPassword');await submit({Email:address});return p.innerText('main');};
    if(process.argv[4]==='legacy'){
      // Wrap fresh tokens from the local SMTP fixture in the original Razor Pages format.
      const oldLink=()=>{
        const url=new URL(links().at(-1)),q=url.searchParams;
        q.set('code',Buffer.from(q.get('code'),'utf8').toString('base64url'));
        if(url.pathname.endsWith('/ResetPassword'))q.delete('userId');
        if(q.has('newEmail')){q.set('email',q.get('newEmail'));q.delete('newEmail');}
        return url.href;
      };
      await p.goto('/Customer/Home/MenuItems?restid=1');
      assert.deepEqual(await p.locator('.filters a').allTextContents(),['All','Main course','Appetizers']);
      await p.getByRole('link',{name:'Appetizers'}).click();
      assert.deepEqual(await p.locator('.card h2').allTextContents(),['Vegetable Biryani']);
      console.log('PASS customer menu uses category IDs rather than alphabetical order');
      await go('Register');
      await submit({Input_Name:'Legacy',Input_PhoneNumber:'9999999999',Input_Address:'Old street',
        Input_Email:email,Input_Password:original,Input_ConfirmPassword:original});
      const confirm=oldLink();
      await p.goto(confirm+'!');await has('invalid');
      await p.goto(confirm);await has('Your email is confirmed');
      await p.goto(confirm);await has('already used');
      console.log('PASS wrapped email confirmation rejects malformed links and replay');
      await p.locator('header button').click();
      await forgot(email);
      const recovery=oldLink();
      await go('ResetPassword?code=bad!');await has('invalid');
      const response=await p.goto(recovery);
      assert.match(response.headers()['cache-control'],/no-store/);
      assert.equal(response.headers()['referrer-policy'],'no-referrer');
      assert.ok(await p.inputValue('#Code')===new URL(links().at(-1)).searchParams.get('code'),'reset form uses decoded token');
      const fields={Email:email,NewPassword:reset,ConfirmPassword:reset};
      const otherPurpose=new URL(recovery);
      otherPurpose.searchParams.set('code',new URL(confirm).searchParams.get('code'));
      await p.goto(otherPurpose.href);await submit(fields);await has('invalid');
      await p.goto(recovery);
      await submit({...fields,Email:'unknown@example.invalid'});await has('invalid');
      await p.goto(recovery);await submit({...fields,ConfirmPassword:original});
      await has('do not match');
      await submit(fields);await has('Password reset');
      await p.goto(recovery);await submit(fields);await has('invalid');
      await login(reset);await go('Manage');await has('Email confirmed');
      console.log('PASS code-only reset checks email, confirmation, single use and login');
      await go('ChangeEmail');await submit({Email:'updated@example.invalid',CurrentPassword:reset});
      const change=oldLink();
      await p.goto(change.replace('updated','forged'));await has('invalid');
      await p.goto(change+'&newEmail=forged@example.invalid');await has('invalid');
      await p.goto(change);await has('Email changed');
      await p.goto(change);await has('already used');
      await go('Manage');await has('updated@example.invalid');
      console.log('PASS original email parameter and wrapped change token bound to new address');
      return;
    }
    for(const [id,category] of [[1,'Main course'],[2,'Pizza only']]){
      await p.goto('/Customer/Home/Menu/'+id);
      assert.deepEqual(await p.locator('.filters a').allTextContents(),['All',category]);
    }
    console.log('PASS restaurant categories exclude unrelated and unavailable items');
    await go('Register');
    await submit({Input_Name:'Test',Input_PhoneNumber:'9999999999',Input_Address:'Old street',
      Input_Email:email,Input_Password:original,Input_ConfirmPassword:original});
    assert.match(p.url(),/RegisterConfirmation$/);await has('Account created');
    assert.equal(links().length,1);
    await go('EditProfile');
    await submit({PhoneNumber:'bad'}); await has('phone');
    await submit({Name:'New Name',PhoneNumber:'8888888888',Address:'New street'});
    await go('Manage'); await has('New Name');await has('New street');await has('8888888888');
    console.log('PASS profile validation, update and persisted details');
    await submit({});
    assert.equal(links().length,2);
    assert.equal(await forgot(email),await forgot('unknown@example.invalid'));
    assert.equal(links().length,2);
    await p.goto(links()[1]+'x');await has('invalid');
    await p.goto(links()[1]);await has('Your email is confirmed');
    await p.goto(links()[1]);await has('already used');
    console.log('PASS SMTP registration, resend, confirmation and invalid links');
    const other=await browser.newPage({baseURL});
    await other.goto('/Identity/Account/Login');
    await other.fill('#Input_Email',email); await other.fill('#Input_Password',original);
    await other.locator('main form button').click();
    await other.goto('/Identity/Account/Manage');assert.match(other.url(),/Manage$/);
    await go('ChangePassword');
    const passwordForm={NewPassword:changed,ConfirmPassword:changed};
    await submit({...passwordForm,CurrentPassword:'Wrong@123'});await has('Incorrect password');
    await submit({...passwordForm,CurrentPassword:original});await has('Password changed');
    await other.goto('/Identity/Account/Manage');assert.match(other.url(),/Account\/Login/);
    console.log('PASS current password required and previous sessions revoked');
    await p.locator('header button').click();
    await login(original);await has('Invalid email or password');
    await login(changed);await go('Manage');await has('New Name');
    await p.locator('header button').click();
    assert.equal(await forgot(email),await forgot('unknown@example.invalid'));
    assert.match(p.url(),/ForgotPasswordConfirmation$/);
    assert.equal(links().length,3);
    const url=links()[2];
    await p.goto(url+'x');await has('invalid');
    await p.goto(url);await submit({NewPassword:reset,ConfirmPassword:original});
    assert.match(p.url(),/ResetPassword/);
    await submit({NewPassword:reset,ConfirmPassword:reset});
    assert.match(p.url(),/Account\/ResetPasswordConfirmation/);await has('Password reset');
    await p.goto(url);await has('invalid');
    await login(changed);await has('Invalid email or password');
    await login(reset);await go('Manage');await has('Email confirmed');
    console.log('PASS confirmed-only recovery, password match, one-use reset and login');
    await p.locator('header button').click();
    await forgot(email);
    await p.goto(links()[3]);
    const legacyReset=await p.request.post('/Identity/Account/ResetPassword',{form:{
      __RequestVerificationToken:await p.locator('main input[name=__RequestVerificationToken]').inputValue(),
      'Input.Email':email,'Input.Code':await p.locator('input[name=Code]').inputValue(),
      'Input.Password':reset,'Input.ConfirmPassword':reset
    }});
    assert.match(legacyReset.url(),/ResetPasswordConfirmation$/);
    await login(reset);await go('Manage');await has('Email confirmed');
    console.log('PASS legacy password reset fields require a valid account token');
    const updated='updated@example.invalid';
    await go('ChangeEmail');await submit({Email:updated,CurrentPassword:'wrong'});await has('Password check failed');
    await go('ChangeEmail');await submit({Email:'admin@fastbite.local',CurrentPassword:reset});await has('available email');
    assert.equal(links().length,4);
    await submit({Email:updated,CurrentPassword:reset});await has('Check your new inbox');
    await go('Manage');await has(email);
    const change=links()[4];
    await p.goto(change.replace('updated','forged'));await has('invalid');
    await go('Manage');await has(email);
    console.log('PASS email change requires password, unique address and matching token');
    await p.goto(change);await has('Email changed');
    await p.goto(change);await has('already used');
    await go('Manage');await has(updated);
    await p.locator('header button').click();
    await login(reset);await has('Invalid email or password');
    await submit({Input_Email:updated,Input_Password:reset});
    await go('Manage');await has('Email confirmed');
    console.log('PASS new email confirmed once and replaces old login');
    await p.locator('header button').click();
    await go('Login');await submit({Input_Email:'admin@fastbite.local',Input_Password:'FastBite@123'});
    await p.goto('/Admin/User');
    const deliveryRow=p.locator('tr').filter({hasText:'delivery@fastbite.local'});
    const failedLock=await p.request.post('/Admin/User/SetLock',{maxRedirects:0,form:{
      id:await deliveryRow.locator('[name=id]').inputValue(),locked:'true',
      __RequestVerificationToken:await deliveryRow.locator('[name=__RequestVerificationToken]').inputValue()
    }});
    assert.equal(failedLock.status(),400);
    assert.equal(await failedLock.text(),'Unable to update user.');
    await p.reload();
    assert.match(await deliveryRow.innerText(),/Active/);
    console.log('PASS SetLock returns 400 without changing the account on Identity write failure');
    await p.goto('/Admin/Category/Create');
    await p.fill('[name=Name]','Disposable');
    await p.click('[type=submit],input[value=Create]');
    const row=p.locator('tr').filter({hasText:'Disposable'});
    for(const accept of [false,true]){
      const dialog=p.waitForEvent('dialog').then(async d=>{
        assert.equal(d.type(),'confirm');
        if(accept) await d.accept();else await d.dismiss();
      });
      await Promise.all([dialog,row.locator('button').click(),...(accept?[p.waitForNavigation()]:[])]);
      await p.reload();assert.equal(await row.count(),accept?0:1);
    }
    console.log('PASS delete cancellation preserves data and confirmation removes it');
    await go('Manage/Email');assert.match(p.url(),/ChangeEmail$/);
    await go('Manage/Index');await has('My profile');
    await go('Manage/TwoFactorAuthentication');await has('Two-step login');
    assert.ok(await p.evaluate(()=>Array.from(document.styleSheets).some(s=>s.href?.includes('bootstrap.min.css')&&s.cssRules.length>100)));
    console.log('PASS legacy profile routes and local Bootstrap');
    const picture=Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/lLYAAAAASUVORK5CYII=','base64');
    await p.goto('/Admin/Offer/Create');
    await p.fill('#Name','PIC10');await p.fill('#Discount','10');await p.fill('#MinimumAmount','0');
    await p.setInputFiles('#image',{name:'bad.png',mimeType:'image/png',buffer:Buffer.from('not an image')});
    await Promise.all([p.waitForNavigation(),p.click('input[type=submit]')]);await has('Upload a PNG');
    await p.setInputFiles('#image',{name:'offer.png',mimeType:'image/png',buffer:picture});
    await Promise.all([p.waitForNavigation(),p.click('input[type=submit]')]);
    const editOffer=async()=>{await has("PIC10");await Promise.all([p.waitForNavigation(),p.locator('tr').filter({hasText:'PIC10'}).getByText('Edit').click()]);};
    await editOffer();
    await Promise.all([p.waitForNavigation(),p.click('input[type=submit]')]);await editOffer();
    const src=await p.locator('img[alt="Current coupon picture"]').getAttribute('src');
    assert.deepEqual(await (await p.request.get(src)).body(),picture);
    await p.goto(src.replace('Picture','Delete'));await has('Delete PIC10?');
    await p.goto('/Admin/Offer');await has('PIC10');
    console.log('PASS invalid upload refused, offer image preserved and GET delete only confirms');
    await p.locator('header button').click();
    for(let n=0;n<5;n++){await go('Login');await submit({Input_Email:updated,Input_Password:'invalid'});}
    assert.match(p.url(),/Lockout$/);await has('Account locked');
    console.log('PASS registration, password confirmations and lockout pages');
    for(const [role,path,expected] of [
      ['customer','MyOrders',[5,4,2,1,6,3]],
      ['owner','Manage',[3,1,2]],
      ['delivery','Delivery',[6,4,5]]
    ]){
      await p.context().clearCookies();
      await go('Login');
      await submit({Input_Email:role+'@fastbite.local',Input_Password:'FastBite@123'});
      await p.goto('/Customer/Order/'+path);
      const ids=async()=>Array.from((await p.innerText('main')).matchAll(/Order #([0-9]+)/g),m=>Number(m[1]));
      assert.deepEqual(await ids(),expected);
      await p.reload();
      assert.deepEqual(await ids(),expected);
      console.log('PASS '+path+' keeps chronological order and resolves ties by ID');
      if(role==='customer'){
        const history=await p.textContent('main');
        assert.ok(history.includes('Order Placed and Pending Confirmation at Restaurant'));
        assert.ok(history.includes('Order Picked by Delivery Person'));
        assert.ok(!history.includes('Order Placed and  Pending') && !history.includes('Order Picked by delivery Person'));
        console.log('PASS history displays canonical status names for legacy orders');
      }else if(role==='owner'){
        await Promise.all([p.waitForNavigation(),p.locator('#order-3').getByText('Accept Order').click()]);
        await p.goto('/Customer/Order/Details/3');
        await has('Order Approved and Food is being Prepared');
        console.log('PASS kitchen accepts legacy pending order');
      }else{
        await Promise.all([p.waitForNavigation(),p.getByText('Mark delivered',{exact:true}).click()]);
        await p.goto('/Customer/Order/Details/6');
        await has('Order Delivered');
        console.log('PASS assigned courier completes legacy picked-up order');
      }
    }
  } finally {await browser.close();}
}
main().catch(e=>{console.error(e.message.split('?userId=')[0]);process.exitCode=1;});
