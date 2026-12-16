// Browser equivalents of the ten FastBite scenarios, using a new local database.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const baseURL = process.argv[2];
assert.match(baseURL, /^http:\/\/127\.0\.0\.1:\d+$/);
async function main() {
  const browser = await chromium.launch({executablePath:process.env.CHROMIUM_PATH});
  const page = await browser.newPage({baseURL});
  page.setDefaultTimeout(5000);
  const go = path => page.goto(path);
  const click = (selector,n=0) => page.locator(selector).nth(n).click();
  const link = (label,n) => click("//a[contains(text(),'"+label+"')]",n);
  const button = label => click("//button[contains(text(),'"+label+"')]");
  const field = (id,value) => page.fill('#'+id,String(value));
  const select = (id,label) => page.selectOption('#'+id,{label});
  const expectText = async (selector,value) => assert.equal(await page.locator(selector).innerText(),String(value));
  const cell = (row,col,value) => expectText('//table/tbody/tr['+row+']/td['+col+']',value);
  const create = () => link('Create New');
  const save = () => click("input[value=Create]");
  const pass = name => console.log('PASS',name);
  const accounts = {
    customer:['Customer@1','Customer'], admin:['Admin@123','ADMIN'],
    delivery:['Delivery@1','DeliveryPerson'], restaurant:['Restaurant@1','RestaurantOwner']
  };
  async function account(name,register=false) {
    const email=name+'1@fastbite.com', [password,role]=accounts[name];
    await go('/Identity/Account/'+(register?'Register':'Login'));
    await field('Input_Email',email);
    await field('Input_Password',password);
    if(register) {
      await field('Input_Name','Test Employee');
      await field('Input_PhoneNumber','77777777777');
      await field('Input_Address','Wallstreet');
      await field('Input_ConfirmPassword',password);
      if(name!=='customer') await click('input[value="'+role+'"]');
    }
    await button(register?'Register':'Log in');
    await expectText('a[title=Manage]','Hello '+email+'!');
  }
  async function dish(category,sub,name,price) {
    await create();
    await select('CategoryId',category);
    const labels=await page.locator('#SubCategoryId option').allTextContents();
    assert.ok(labels.includes(sub) && !labels.includes(category==='Biryani'?'Beverages':'Veg'));
    await select('SubCategoryId',sub);
    await field('MenuItem_Name',name);
    await field('MenuItem_description','Fresh food');
    await field('MenuItem_price',price);
    await save();
  }
  async function add(n,count) {
    await link('Add To Cart',n);
    await field('Count',5);
    await button('AddToCart');
    await expectText('a[href="/Customer/Cart/PlaceOrder"]','Cart('+count+')');
  }
  const total = value => expectText('#Total',value);
  async function place() {
    await button('PlaceOrder');
    await expectText('#orderstatus','Order Placed and Pending Confirmation at Restaurant');
    await expectText('a[href="/Customer/Cart/PlaceOrder"]','Cart(0)');
  }
  const pending = id => '/Customer/Order/PendingRestaurantOrderDetails?restid='+id;
  try {
    await account('customer',true); pass('addCustomer');
    await button('Logout');
    await account('customer'); pass('loginCustomer');
    for(const [name,test] of [['admin','addAdmin'],['delivery','addDeliveryPerson'],['restaurant','addRestaurantOwner']]) {
      await button('Logout');
      await account(name,true); pass(test);
    }
    await account('admin');
    await go('/Admin/Category');
    for(const [name,row] of [['Apetizer',2],['Biryani',3]]) {
      await create(); await field('Name',name); await save(); await cell(row,1,name);
    }
    await link('Edit'); await field('Name','Apetizer1'); await click('input[value=Update]');
    await cell(2,1,'Apetizer1'); pass('addCategory');
    await go('/Admin/SubCategory');
    for(const [name,row] of [['Beverages',2],['Mocktails',3],['Veg',4]]) {
      await create();
      if(row===4) await select('ddCategoryList','Biryani');
      await field('subCategory_Name',name); await save();
      await cell(row,1,name); await cell(row,2,row===4?'Biryani':'Apetizer1');
    }
    await link('Edit'); await field('subCategory_Name','Beverages1');
    await go('/Admin/Offer'); await create(); await field('Name','100OFF');
    await select('CouponType','Rupee'); await field('Discount',100);
    await field('MinimumAmount',250); await click('#isActive'); await save();
    await cell(2,1,'100OFF'); pass('addSubcategory');
    await account('restaurant'); await link('Restaurants');
    for(const i of [1,2]) {
      await create(); await field('RestaurantName','Restaurant'+i);
      await field('Address','Wallstreet'); await save(); await cell(i+1,1,'Restaurant'+i);
    }
    await link('MenuItems',1);
    await dish('Biryani','Veg','Dumbiryani',190);
    await dish('Apetizer1','Beverages','Lemonade',110);
    await cell(1,1,'Dumbiryani'); await cell(2,1,'Lemonade');
    await link('Edit');
    assert.equal(await page.locator('#SubCategoryId option:checked').textContent(),'Veg');
    await select('CategoryId','Apetizer1');
    assert.equal(await page.inputValue('#SubCategoryId'),'');
    assert.equal(await page.locator('#SubCategoryId option',{hasText:'Veg'}).count(),0);
    pass('category filters subcategories on create and edit');
    await link('Restaurants'); await link('MenuItems');
    await dish('Biryani','Veg','vegbiryani',130); await cell(1,1,'vegbiryani'); pass('addRestaurant');
    await account('customer'); await link('order Now');
    await add(0,1); await add(0,1);
    await link('Cart(1)'); await total(1300);
    await field('offercode','100OFF'); await button('Apply'); await total(1200);
    await link('FastBite'); await link('order Now',1); await add(0,1); await add(1,2);
    await link('Cart(2)'); await total(1500);
    const lineIds=await page.locator('.cart-line form[action$="/Update"] input[name=id]').evaluateAll(inputs=>inputs.map(i=>i.value));
    assert.equal(lineIds.length,2);
    const change=(op,id)=>page.locator('#cart-'+op+'-'+id).click();
    for(const [op,amount] of [['add',1800],['minus',1500]]) {
      for(const id of lineIds) await change(op,id);
      await total(amount);
    }
    await field('offercode','100OFF'); await button('Apply'); await total(1400);
    await page.reload(); await total(1400);
    await change('add',lineIds[0]); await change('minus',lineIds[0]); await total(1400);
    await button('Remove'); await total(1500); await place();
    await link('FastBite'); await link('order Now',1); await add(0,1);
    await link('Cart(1)'); await total(550); await place(); pass('placeOrder');
    await account('restaurant'); await link('Restaurants');
    await click('a[href="'+pending(1)+'"]'); assert.equal(await page.locator('details').count(),0);
    await link('Restaurants'); await click('a[href="'+pending(2)+'"]');
    for(const label of ['Accept Order','Cancel Order']) assert.equal(await page.locator('a',{hasText:label}).count(),2);
    await link('Accept Order'); await link('Accept Order');
    await account('customer'); await link('OrderHistory');
    assert.equal(await page.locator('.card').count(),2);
    assert.deepEqual((await page.locator('.card li').allTextContents()).sort(),['5 × Dumbiryani','5 × Lemonade','5 × Lemonade']);
    pass('order history includes dish names and quantities');
    await page.clock.install();
    await page.reload();
    let refreshes=0;
    const countRefresh=frame=>{if(frame===page.mainFrame()) refreshes++;};
    page.on('framenavigated',countRefresh);
    await page.clock.fastForward(29000);
    assert.equal(refreshes,0);
    await Promise.all([page.waitForNavigation(),page.clock.fastForward(1000)]);
    assert.equal(await page.locator('.card').count(),2);
    page.off('framenavigated',countRefresh);
    assert.equal(refreshes,1);
    pass('active order history refreshes after 30 seconds');
    assert.deepEqual(await page.locator('.orderstatus').allTextContents(),Array(2).fill('Order Approved and Food is being Prepared'));
    await account('restaurant'); await link('Restaurants'); await click('a[href="'+pending(2)+'"]');
    await link('Order Prepared'); await link('Cancel Order');
    assert.equal(await page.locator('details').count(),0);
    await account('customer'); await link('OrderHistory');
    assert.deepEqual((await page.locator('.orderstatus').allTextContents()).sort(),['Order Cancelled','Order Ready for Pickup']);
    accounts.other=['Restaurant@2','RestaurantOwner'];
    await account('other',true);
    assert.equal((await go(pending(2))).status(),404);
    pass('confirmorder');

    // Simulate a second tab changing the quantity after the quick order form opened.
    await account('customer'); await link('order Now'); await add(0,1);
    await go('/Customer/Cart');
    const update=page.locator('form[action$="/Update"]').first();
    const form=await update.evaluate(f=>Object.fromEntries(new FormData(f)));
    const changed=await page.request.post('/Customer/Cart/Update',{form:{...form,quantity:6}});
    assert.ok(changed.ok());
    await button('PlaceOrder');
    assert.match(await page.innerText('main'),/cart changed/i);
    await field('Name','New Recipient');
    await field('Address','42 New Street');
    await field('Phone','9876543210');
    await button('Place order');
    await page.waitForURL('**/Order/Details/*');
    const order=await page.innerText('main');
    for(const value of ['New Recipient','42 New Street','9876543210']) assert.ok(order.includes(value),order);
    pass('Quick order retry saves the edited delivery details');
  } catch(error) {
    console.error(page.url(),(await page.locator('body').innerText()).slice(0,600));
    throw error;
  } finally {await browser.close();}
}
main().catch(error=>{console.error(error);process.exitCode=1;});
