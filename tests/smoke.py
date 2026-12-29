"""HTTP workflow tests. Run against a fresh Development database, never real data."""
from concurrent.futures import ThreadPoolExecutor
from threading import Barrier
import sys, re, html, uuid, urllib.request, urllib.parse, urllib.error, http.cookiejar
BASE=sys.argv[1] if len(sys.argv)>1 else 'http://localhost:5081'
class Client:
 def __init__(self): self.opener=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
 def request(self,path,data=None):
  req=urllib.request.Request(BASE+path,urllib.parse.urlencode(data).encode() if data is not None else None)
  try:
   with self.opener.open(req) as r:return r.status,r.read().decode(),r.url
  except urllib.error.HTTPError as e:return e.code,e.read().decode(),e.url
 def get(self,path):
  status,body,url=self.request(path);assert status==200,(path,status,body[:300]);return body
 def post(self,path,data,form=None):
  body=self.get(form or path);data=dict(data);data['__RequestVerificationToken']=field(body,'__RequestVerificationToken');return self.request(path,data)
 def login(self,email):
  status,body,_=self.post('/Identity/Account/Login',{'Email':email,'Password':'FastBite@123'});assert status==200 and 'title="Manage"' in body,body[:300]
def field(body,name):
 for tag in re.findall(r'<input\b[^>]*>',body):
  attrs=dict(re.findall(r'([\w-]+)="([^"]*)"',tag))
  if attrs.get('name')==name:return html.unescape(attrs.get('value',''))
 raise AssertionError('Field not found: '+name)
def check(label):print('PASS',label,flush=True)
customer=Client();owner=Client();admin=Client();delivery=Client();other=Client()
assert 'Spice Kitchen' in customer.get('/');check('Restaurant catalogue')
status,_,_=customer.request('/Customer/Cart/Add',{'id':1,'quantity':1});assert status in (200,400) # anonymous challenge or CSRF rejection
customer.login('customer@fastbite.local');owner.login('owner@fastbite.local');admin.login('admin@fastbite.local');delivery.login('delivery@fastbite.local');check('All four demo logins')
status,_,_=customer.request('/Admin/Category');assert status==403;check('Customer blocked from admin')
status,_,_=customer.request('/Customer/Cart/Add',{'id':1,'quantity':1});assert status==400;check('Anti-forgery enforced')
for path in ['/Admin/Category','/Admin/Category/Create','/Admin/SubCategory','/Admin/SubCategory/Create','/Admin/Offer','/Admin/Offer/Create','/Admin/User','/Admin/User/Create']:admin.get(path)
for path in ['/Admin/Restaurant','/Admin/Restaurant/Create','/Admin/Restaurant/Edit/1','/Admin/MenuItem?restaurantId=1','/Admin/MenuItem/Create?restaurantId=1','/Admin/MenuItem/Edit/1']:owner.get(path)
check('Management pages render')
email='test-'+uuid.uuid4().hex[:10]+'@example.test'
status,body,_=other.post('/Identity/Account/Register',{'Name':'Test Customer','Email':email,'PhoneNumber':'9876543210','Address':'Test street','Password':'FastBite@123','ConfirmPassword':'FastBite@123','Role':'Customer'})
assert status==200 and 'title="Manage"' in body;check('Registration automatically signs in')
status,_,_=other.request('/Admin/Restaurant/Edit/1');assert status==403;check('Restaurant ownership access protected')
customer.post('/Customer/Cart/Add',{'id':1,'quantity':2},'/Customer/Home/Details/1')
customer.post('/Customer/Cart/Add',{'id':3,'quantity':1},'/Customer/Home/Details/3')
body=customer.get('/Customer/Cart');assert 'Margherita' in body or 'Pizza' in body;assert 'Paneer Butter Masala' not in body;check('Changing restaurant replaces cart')
customer.post('/Customer/Cart/Add',{'id':1,'quantity':2},'/Customer/Home/Details/1')
body=customer.get('/Customer/Cart?coupon=WELCOME10');assert '448.20' in body;check('Coupon total calculated on server')
body=customer.get('/Customer/Cart?coupon=INVALID');assert 'invalid or inactive' in body;check('Invalid coupon rejected')
body=customer.get('/Customer/Cart/Checkout?coupon=WELCOME10');token=field(body,'__RequestVerificationToken');key=field(body,'CheckoutKey')
data={'Name':'Test Customer','Phone':'9876543210','Address':'Test street','Coupon':'WELCOME10','CheckoutKey':key,'__RequestVerificationToken':token}
for invalid in (dict(Phone='bad'),dict(Address='')):
    status,body,_=customer.request('/Customer/Cart/Checkout',dict(data,**invalid))
    assert status==200 and 'validation-summary-errors' in body and 'Total ₹448.20' in body
    assert field(body,'Coupon')=='WELCOME10' and field(body,'CheckoutKey')==key
check('Invalid delivery details preserve the discount and checkout key')
status,body,_=customer.request('/Customer/Cart/Checkout',dict(data,Coupon='INVALID'))
assert status==200 and 'invalid or inactive' in body and 'Total ₹498.00' in body and not field(body,'Coupon')
check('Rejected coupon shows an error and clears the stale code')
status,body,url=customer.request('/Customer/Cart/Checkout',data);assert status==200 and '448.20' in body,(status,body[:300]);orderid=int(url.rsplit('/',1)[1]);check('Checkout creates order')
status,_,url2=customer.request('/Customer/Cart/Checkout',data);assert status==200 and url2==url;check('Repeated checkout does not duplicate order')
assert 'Your cart is empty' in customer.get('/Customer/Cart');check('Checkout clears cart')
status,_,_=other.request('/Customer/Order/Details/'+str(orderid));assert status==403;check('Another customer cannot read order')
def check_order_versions(actor,action,page,**fields):
    path='/Customer/Order/'+action
    current=field(actor.get(page),'version')
    for invalid in ({},{'version':''},{'version':'bad'},{'version':-1},{'version':'2147483648'},{'version':current,'Version':'1'}):
        status,_,_=actor.post(path,dict(id=orderid,**fields,**invalid),page)
        assert status==400,(action,invalid,status)
    assert field(actor.get(page),'version')==current
    check(action+' rejects missing, malformed, negative, overflowing and duplicate versions')
    if int(current)>0:
        status,body,_=actor.post(path,dict(id=orderid,version=int(current)-1,**fields),page)
        if action=='Transition':
            assert status==200 and 'Order changed or transition is invalid.' in body
        else:
            assert status==409
        assert field(actor.get(page),'version')==current
        check(action+' rejects a stale version without changing the order')

for state in ['Order Approved and Food is being Prepared','Order Ready for Pickup']:
 check_order_versions(owner,'Transition','/Customer/Order/Manage',status=state)
 body=owner.get('/Customer/Order/Manage');version=field(body,'version')
 status,_,_=owner.post('/Customer/Order/Transition',{'id':orderid,'version':version,'status':state},'/Customer/Order/Manage');assert status==200
 assert state in customer.get('/Customer/Order/Details/'+str(orderid))
check('Kitchen accepts and prepares order')
confirm='/Customer/Order/ConfirmOrder/'+str(orderid)
assert 'Order Ready' in customer.get(confirm)
for actor in (other,owner,admin,delivery):
    assert actor.request(confirm)[0]==404
assert customer.request('/Customer/Order/ConfirmOrder/999999')[0]==404
assert owner.request('/Customer/Order/Details/'+str(orderid))[0]==200
check('Customer-only confirmation keeps modern role permissions separate')
queue='/Customer/Order/Delivery'
courier=Client()
courier.post('/Identity/Account/Register',dict(Name='Courier B',Email='courier-b@example.test',PhoneNumber='9123456789',Address='Main road',Password='FastBite@123',ConfirmPassword='FastBite@123',Role='DeliveryPerson'))
private=[data[k] for k in ('Name','Phone','Address')]
for actor in (courier,delivery):
    waiting=actor.get(queue)
    assert 'Claim delivery' in waiting and 'Spice Kitchen' in waiting and all(s not in waiting for s in private)
check('Unclaimed deliveries expose pickup information only')
check_order_versions(delivery,'Deliver',queue)
for state in ['Delivery Person Assigned','Order Picked by Delivery Person','Order Delivered']:
 body=delivery.get('/Customer/Order/Delivery');version=field(body,'version')
 status,_,_=delivery.post('/Customer/Order/Deliver',{'id':orderid,'version':version},'/Customer/Order/Delivery');assert status==200
 assert state in customer.get('/Customer/Order/Details/'+str(orderid))
 if state=='Delivery Person Assigned':
    assert all(s in delivery.get(queue) for s in private)
    assert 'Claim delivery' not in courier.get(queue) and all(s not in courier.get(queue) for s in private)
    assert courier.request('/Customer/Order/Details/'+str(orderid))[0]==403
    assert delivery.request(confirm)[0]==404
    check('Only assigned courier sees delivery contact details in the queue')
check('Delivery claim, pickup and completion')
print('ALL WORKFLOW CHECKS PASSED')
# Data management and negative-path checks.
marker=uuid.uuid4().hex[:8]
def rowid(body,text):
 row=next(r for r in re.findall(r'<tr>.*?</tr>',body,re.S) if text in r)
 return int(re.search(r'/Edit/(\d+)',row).group(1))
name='Category-'+marker
status,body,_=admin.post('/Admin/Category/Save',{'Name':name},'/Admin/Category/Create');assert status==200 and name in body
cid=rowid(body,name)
status,body,_=admin.post('/Admin/Category/Save',{'Name':name},'/Admin/Category/Create');assert status==200 and 'validation-summary-errors' in body
admin.post('/Admin/Category/Save',{'Id':cid,'Name':name+' updated'},'/Admin/Category/Edit/'+str(cid))
sname='Sub-'+marker
status,body,_=admin.post('/Admin/SubCategory/Save',{'Name':sname,'CategoryId':cid},'/Admin/SubCategory/Create');assert status==200 and sname in body
sid=rowid(body,sname)
admin.post('/Admin/Category/Delete',{'id':cid},'/Admin/Category');assert name in admin.get('/Admin/Category');check('Category/subcategory CRUD and referenced-delete protection')
admin.post('/Admin/SubCategory/Delete',{'id':sid},'/Admin/SubCategory')
admin.post('/Admin/Category/Delete',{'id':cid},'/Admin/Category');assert name not in admin.get('/Admin/Category')
status,body,_=admin.post('/Admin/Offer/Save',{'Code':'BAD'+marker,'IsPercentage':'true','Value':101,'MinimumInPaise':0,'IsActive':'true'},'/Admin/Offer/Create');assert status==200 and 'validation-summary-errors' in body;check('Discount cannot exceed 100 percent')
# A real second owner must also be unable to edit the first owner's restaurant.
secondowner=Client();owneremail='owner-'+marker+'@example.test'
status,body,_=secondowner.post('/Identity/Account/Register',{'Name':'Second Owner','Email':owneremail,'PhoneNumber':'9876543210','Address':'Test street','Password':'FastBite@123','ConfirmPassword':'FastBite@123','Role':'RestaurantOwner'});assert status==200
status,_,_=secondowner.request('/Admin/Restaurant/Edit/1');assert status==404;check('Ownership enforced between two restaurant owners')
status,body,_=owner.post('/Admin/Restaurant/Save',{'Name':'Test kitchen '+marker,'Address':'Test address'},'/Admin/Restaurant/Create');assert status==200 and 'Test kitchen '+marker in body;check('Owner creates restaurant')
# Locking a user invalidates an already-issued session on its next request.
body=admin.get('/Admin/User');row=next(r for r in re.findall(r'<tr>.*?</tr>',body,re.S) if email in r);uid=field(row,'id')
toggle='/Admin/User/ToggleLock'
def toggle_form():
    return dict(id=uid,__RequestVerificationToken=field(admin.get('/Admin/User'),'__RequestVerificationToken'))
lockRequest=toggle_form()
assert admin.request(toggle,lockRequest)[0]==200
assert admin.request(toggle,lockRequest)[0]==409
check('Replaying a legacy lock cannot unlock the account')
status,_,url=other.request('/Customer/Cart');assert '/Identity/Account/Login' in url;check('Lock revokes existing user session')
unlockRequest=toggle_form()
assert admin.request(toggle,unlockRequest)[0]==200
assert admin.request(toggle,unlockRequest)[0]==409
assert admin.request(toggle,lockRequest)[0]==409
other.login(email)
check('Unlock restores login')
check('Old lock and unlock forms cannot reverse later changes')
assert admin.request(toggle,dict(id=uid))[0]==400
assert customer.post(toggle,dict(id=uid),'/Customer/Cart')[0]==403
check('Legacy toggle still requires antiforgery and admin privileges')
# Terminal order state cannot be reversed, even by its owner.
status,_,_=owner.post('/Customer/Order/Transition',{'id':orderid,'version':5,'status':'Order Approved and Food is being Prepared'},'/Customer/Order/Manage')
assert 'Order Delivered' in customer.get('/Customer/Order/Details/'+str(orderid));check('Invalid order transition rejected')
print('ALL MANAGEMENT AND NEGATIVE-PATH CHECKS PASSED')

# Catalogue integrity and monetary boundaries on the isolated demo store.
def save(section, fields, action='Save', valid=True):
    root='/Admin/'+section
    actor=owner if section=='MenuItem' else admin
    form='/Create?restaurantId=1' if actor is owner else '/Create'
    status,body,_=actor.post(root+'/'+action,fields,root+form)
    assert status==200 and ('validation-summary-errors' in body)==(not valid), (section,status,fields)
    return body

for price in ('79228162514264337593543950335','100000.01','1.001'):
    body=save('MenuItem',dict(RestaurantId=1,Name='Boundary',Description='Test',Price=price,
        CategoryId=1,SubCategoryId=1),valid=False)
    assert ('two decimal places' if price=='1.001' else 'between') in body
check('Extreme, over-limit and fractional-paise menu prices return validation errors')

cid=rowid(save('Category',dict(Name='Biryani')),'Biryani')
save('Category',dict(Name=' biryani '),valid=False)
save('Category',dict(Id=cid,Name='MAIN COURSE'),valid=False)
save('SubCategory',dict(Name='vegetarian',CategoryId=1),valid=False)
save('SubCategory',dict(Name='Vegetarian',CategoryId=cid))
check('Case-insensitive category names and parent-scoped subcategories')
body=save('SubCategory',dict(Id=1,Name='Moved',CategoryId=cid),valid=False)
assert 'Cannot move' in body
save('SubCategory',dict(Id=1,Name='Green',CategoryId=1))
sid=rowid(save('SubCategory',dict(Name='Free',CategoryId=1)),'Free')
save('SubCategory',dict(Id=sid,Name='Free',CategoryId=cid))
check('Used subcategory can be renamed but only unused ones can move')

for code,rate,valid in [('TEN',10,True),('PART',12.5,True),('BIG',90,True),('INVALIDRATE',1.001,False)]:
    save('Offer',dict(Code=code,IsPercentage='true',Discount=rate,MinimumAmount=0,IsActive='true'),'SaveAmounts',valid)

amounts='/Admin/Offer/SaveAmounts'
couponFields=dict(Code='TYPECHECK',Discount=20,MinimumAmount=0,IsActive='true')
for invalid in ({},{'IsPercentage':''},{'IsPercentage':'invalid'},{'IsPercentage':'true','isPercentage':'false'}):
    status,_,_=admin.post(amounts,dict(couponFields,**invalid),'/Admin/Offer/Create')
    assert status==400,(invalid,status)
assert 'TYPECHECK' not in admin.get('/Admin/Offer')
check('Missing, blank, malformed and duplicate coupon types cannot create an offer')
offers=save('Offer',dict(couponFields,IsPercentage='false'),'SaveAmounts')
offerRow=next(row for row in re.findall(r'<tr>.*?</tr>',offers,re.S) if 'TYPECHECK' in row)
assert '20.00' in offerRow and '20%' not in offerRow
check('Explicit false saves a fixed rupee discount')
editFields=dict(couponFields,Id=rowid(offers,'TYPECHECK'),Code='CHANGEDTYPE')
assert admin.post(amounts,editFields,'/Admin/Offer/Create')[0]==400
offers=admin.get('/Admin/Offer')
assert 'CHANGEDTYPE' not in offers and 'TYPECHECK' in offers
check('Missing coupon type leaves the existing offer unchanged')

def menu(item,price):
    label='Test dish '+str(item)
    body=save('MenuItem',dict(Id=item,RestaurantId=1,Name=label,Description='Dish',Price=price,
        CategoryId=1,SubCategoryId=1,IsAvailable='true'))
    return rowid(body,label)

def add(item,quantity):
    assert customer.post('/Customer/Cart/Add',dict(id=item,quantity=quantity),'/Customer/Home/Details/'+str(item))[0]==200

add(1,1)
for price,code,total in [('199.99','TEN','179.99'),('1.05','TEN','0.95'),('1.15','TEN','1.03'),('8','PART','7')]:
    menu(1,price)
    assert f'id="Total">{total}</span>' in customer.get('/Customer/Cart?coupon='+code), (price,code)
check('Decimal percentage, nearest paise and both midpoint directions')
for item in (1,2,0):
    add(menu(item,100000),98 if item==1 else 99)
assert 'id="Total">29700000</span>' in customer.get('/Customer/Cart')
status,body,url=customer.post('/Customer/Cart/PlaceOrder',dict(checkoutKey=str(uuid.uuid4()),coupon='BIG'),'/Customer/Cart?coupon=BIG')
assert status==200 and '/Order/Details/' in url and '26730000.00' in body and '2970000.00' in body
check('Cart and persisted order with subtotal and discount beyond Int32')

# Older URLs must still enforce the same roles and ownership checks.
latest=int(url.rsplit('/',1)[1])
assert owner.post('/Customer/Order/ChangeStatus',dict(id=latest,restid=1,operation='accept'),'/Customer/Order/Manage')[0]==200
assert 'Order Approved' in customer.get('/Customer/Order/Details/'+str(latest))
assert customer.post('/Customer/Order/ChangeStatus',dict(id=latest,restid=1,operation='cancel'),'/Customer/Cart')[0]==403
check('Legacy kitchen status changes require restaurant ownership')
change='/Customer/Order/ChangeStatus'
for op in ('accept','unknown'):
    assert owner.post(change,dict(id=latest,restid=1,operation=op),'/Customer/Order/Manage')[0]==400
assert secondowner.post(change,dict(id=latest,restid=1,operation='ready'),'/Customer/Cart')[0]==404
assert 'Order Approved' in customer.get('/Customer/Order/Details/'+str(latest))
check('Legacy invalid transitions return 400 and other owners get 404 without changing state')
assert 'AddToCart' in customer.get('/Customer/CartItem/AddToCart/1')
status,_,_=customer.post('/Customer/CartItem/AddToCart',dict(MenuItemId=1,Count=1),'/Customer/Home/Details/1')
assert status==200
line=field(customer.get('/Customer/Cart'),'id')
assert customer.post('/Customer/Cart/Change',dict(id=line,operation='add'),'/Customer/Cart')[0]==200
assert 'id="Total">200000</span>' in customer.get('/Customer/Cart')
assert 'Your cart is empty' in customer.post('/Customer/Cart/Change',dict(id=line,operation='delete'),'/Customer/Cart')[1]
check('Legacy cart entry, quantity and removal')
assert 'Test dish' in owner.get('/Admin/MenuItem?restid=1')
assert 'CategoryId' in owner.get('/Admin/MenuItem/Create?restid=1')
assert 'OldCategory' in admin.post('/Admin/Category/Create',dict(Name='OldCategory'),'/Admin/Category/Create')[1]
assert 'OldSub' in admin.post('/Admin/SubCategory/Create',{'subCategory.Name':'OldSub','subCategory.CategoryId':1},'/Admin/SubCategory/Create')[1]
assert 'OLD10' in admin.post('/Admin/Offer/Create',dict(Name='OLD10',CouponType='0',Discount=10,MinimumAmount=0,isActive='true'),'/Admin/Offer/Create')[1]
for section in ('Category','SubCategory','Offer'):
    assert 'Cancel' in admin.get('/Admin/'+section+'/Delete/1')
    assert customer.request('/Admin/'+section+'/Delete/1')[0]==403
check('Legacy admin forms and read-only deletion confirmation')
assert 'Legacy kitchen' in owner.post('/Admin/Restaurant/Create',dict(RestaurantName='Legacy kitchen',Address='Test street'),'/Admin/Restaurant/Create')[1]
legacy={'MenuItem.Name':'Old menu','MenuItem.Description':'Local dish','MenuItem.Price':'45.50','MenuItem.RestaurantId':1,'MenuItem.CategoryId':1,'MenuItem.SubCategoryId':1}
assert 'Old menu' in owner.post('/Admin/MenuItem/Create',legacy,'/Admin/MenuItem/Create?restid=1')[1]
for locked in ('true','true','false'):
    assert admin.post('/Admin/User/SetLock',dict(id=uid,locked=locked),'/Admin/User')[0]==200
    if locked=='true':
        assert 'Account locked' in other.post('/Identity/Account/Login',dict(Email=email,Password='FastBite@123'))[1]
other.login(email)
check('Legacy restaurant, menu and idempotent lock actions')
priceForm='/Admin/MenuItem/Create?restid=1'
markup=owner.get(priceForm)
assert 'min="0.01" max="100000"' in markup
for price in ('0','-1','1.001','100000.01'):
    bad=owner.post('/Admin/MenuItem/Create',{**legacy,'MenuItem.Price':price},priceForm)[1]
    assert 'validation-summary-errors' in bad and 'Old menu' in bad
check('Legacy menu rejects invalid prices and preserves fields for correction')

# Razor Pages originally named the identity fields Input.* and posted rdUserRole.
legacy=Client()
identity={'Input.Name':'Old form','Input.Email':'legacy@example.invalid','Input.PhoneNumber':'9876543210',
          'Input.Address':'Test street','Input.Password':'FastBite@123','Input.ConfirmPassword':'FastBite@123'}
register='/Identity/Account/Register'
partial={**identity,'Input.Password':'Ab1@xy','Input.ConfirmPassword':'Ab1@xy'}
del partial['Input.PhoneNumber'],partial['Input.Address']
retry=legacy.post(register,partial)[1]
assert all(value in retry for value in ('phone number to complete','address to complete','at least 8 characters','legacy@example.invalid','Old form'))
assert 'Ab1@xy' not in retry
check('Old registration keeps non-secret fields and requires stronger password, address and phone')
assert 'cannot be self-registered' in legacy.post(register,dict(identity,rdUserRole='unknown'))[1]
assert 'Account created' in legacy.post(register,dict(identity,rdUserRole='RestaurantOwner'))[1]
assert 'My restaurants' in legacy.get('/Admin/Restaurant')
legacy=Client()
assert 'title="Manage"' in legacy.post('/Identity/Account/Login',{k:identity[k] for k in ('Input.Email','Input.Password')})[1]
assert 'My restaurants' in legacy.get('/Admin/Restaurant')
check('Original registration, role validation and login fields')

# A token-only order POST must use the server-side coupon and remain idempotent.
add(1,1)
customer.post('/Customer/Cart/Coupon',dict(offercode='TEN',operation='apply'),'/Customer/Cart')
legacyOrder='/Customer/Cart/PlaceOrder'
token=field(customer.get(legacyOrder),'__RequestVerificationToken')
legacyPost={'__RequestVerificationToken':token}
status,body,url=customer.request(legacyOrder,legacyPost)
assert status==200 and '/Order/Details/' in url and '90000.00' in body and 'Dish' in body
assert customer.request(legacyOrder,legacyPost)[2]==url
check('Legacy PlaceOrder applies the coupon once and returns the same order on retry')
save('MenuItem',dict(Id=1,RestaurantId=1,CategoryId=1,SubCategoryId=1,Name='Revised',Description='Revised description',Price=50,IsAvailable='true'))
saved=customer.get(urllib.parse.urlsplit(url).path)
assert 'Revised description' not in saved and 'Dish' in saved
status,raw,_=customer.post('/Identity/Account/DownloadPersonalData',dict(password='FastBite@123'),'/Identity/Account/PersonalData')
import json
record=next(o for o in json.loads(raw)['Orders'] if o['Id']==int(url.split('/')[-1]))
assert record['Email']=='customer@fastbite.local' and record['Items'][0]['MenuItemId']==1 and record['Items'][0]['Description']=='Dish'
check('Order preserves customer email, item ID and description after menu changes')

# Two independent cookie jars share a customer's cart, even for identical repeat purchases.
device=Client()
device.login('customer@fastbite.local')
def order_form(client):
    body=client.get(legacyOrder)
    return dict(__RequestVerificationToken=field(body,'__RequestVerificationToken'),
                checkoutKey=field(body,'checkoutKey'))
add(1,1)
first=order_form(customer)
first_url=customer.request(legacyOrder,first)[2]
assert '/Order/Details/' in first_url
device.post('/Customer/Cart/Add',dict(id=1,quantity=1),'/Customer/Home/Details/1')
second=order_form(customer)
assert first['checkoutKey']!=second['checkoutKey'], 'new cart reused previous checkout key'
device_form=order_form(device)
assert second['checkoutKey']==device_form['checkoutKey']
status,body,location=customer.request(legacyOrder,first)
assert status==200 and 'cart changed' in body.lower() and '/Order/Details/' not in location
assert order_form(device)['checkoutKey']==second['checkoutKey']
second_url=customer.request(legacyOrder,dict(__RequestVerificationToken=second['__RequestVerificationToken']))[2]
assert '/Order/Details/' in second_url and second_url!=first_url
assert device.request(legacyOrder,device_form)[2]==second_url
check('Two devices, identical repeat order, stale form rejection and safe retry')

add(1,1)
old=order_form(customer)
device.post('/Customer/Cart/Add',dict(id=1,quantity=1),'/Customer/Home/Details/1')
status,body,_=customer.request(legacyOrder,old)
assert status==200 and 'cart changed' in body.lower()
assert field(body,'CheckoutKey')==order_form(device)['checkoutKey']
check('A quantity change on another device requires a fresh checkout review')

account='/Identity/Account/'
target='/Customer/Cart?coupon=A%26B&source=login'
visitor=Client()
login=visitor.get(account+'Login?'+urllib.parse.urlencode(dict(returnUrl=target)))
links=re.findall(r'href="([^"]*Account/Register[^"]*)"',login)
assert len(links)>=2
for href in links:
    link=html.unescape(href)
    assert urllib.parse.parse_qs(urllib.parse.urlsplit(link).query)['returnUrl']==[target],link
form=visitor.get(link)
details=dict(Name='Visitor',Address='Local street',PhoneNumber='9876543210',
             Email='visitor@example.invalid',Password='FastBite@123',ConfirmPassword='mismatch',
             returnUrl=field(form,'returnUrl'),__RequestVerificationToken=field(form,'__RequestVerificationToken'))
status,body,_=visitor.request(account+'Register',details)
assert status==200 and field(body,'returnUrl')==target
details.update(ConfirmPassword=details['Password'],__RequestVerificationToken=field(body,'__RequestVerificationToken'))
assert visitor.request(account+'Register',details)[2]==BASE+target
check('Login to registration preserves local destination across validation errors')
assert visitor.post(account+'Logout',dict(returnUrl='/Customer/Home/Privacy'),'/')[2]==BASE+'/Customer/Home/Privacy'
assert '/Account/Login' in visitor.request('/Customer/Cart')[2]
check('Logout honors local destination and ends authentication')
for dest in ['', '//127.0.0.1:1/foreign']:
    visitor.login(details['Email'])
    assert visitor.post(account+'Logout',dict(returnUrl=dest),'/')[2]==BASE+'/'
check('Logout defaults to home and rejects non-local destinations')
details.update(Email='second-visitor@example.invalid',returnUrl='https://127.0.0.1:1/foreign')
assert visitor.post(account+'Register',details)[2]==BASE+account+'RegisterConfirmation'
check('Registration rejects non-local destinations')

categories=save('Category',dict(Name='AAA last category'))
assert categories.index('OldCategory')<categories.index('AAA last category')
offers=save('Offer',dict(Code='AAA-LAST',Value=10,MinimumInPaise=0,IsActive='true'))
assert offers.index('OLD10')<offers.index('AAA-LAST')
add(2,1)
cartRows=customer.get('/Customer/Cart')
assert cartRows.index('Revised')<cartRows.index('Test dish 2')
check('Category, offer and cart lists follow insertion IDs')

# Repricing a still-valid coupon must not silently change an accepted total.
offer=dict(Code='REVIEW20',IsPercentage='true',Discount=20,MinimumAmount=0,IsActive='true')
offerId=rowid(save('Offer',offer,'SaveAmounts'),'REVIEW20')
visitor.post('/Customer/Cart/Add',dict(id=1,quantity=1),'/Customer/Home/Details/1')
checkout='/Customer/Cart/Checkout'
quote=visitor.get(checkout+'?coupon=REVIEW20')
assert 'Total ₹40.00' in quote
originalKey=field(quote,'CheckoutKey')
save('Offer',dict(offer,Id=offerId,Discount=10),'SaveAmounts')
payload=dict(Name='Visitor',Phone='9876543210',Address='Local street',Coupon='REVIEW20',
             CheckoutKey=originalKey,__RequestVerificationToken=field(quote,'__RequestVerificationToken'))
status,review,location=visitor.request(checkout,payload)
assert status==200 and location==BASE+checkout and 'cart changed' in review.lower(),location
assert 'Total ₹45.00' in review and 'Discount ₹5.00' in review and field(review,'CheckoutKey')!=originalKey
assert 'Revised' in visitor.get('/Customer/Cart')
assert 'Revised · 1 × ₹50.00' in review and 'Subtotal ₹50.00' in review
check('Changed coupon discount requires a fresh review before ordering')
payload.update(CheckoutKey=field(review,'CheckoutKey'),__RequestVerificationToken=field(review,'__RequestVerificationToken'))
same=visitor.get(checkout+'?coupon=TEN')
assert 'Total ₹45.00' in same and field(same,'CheckoutKey')!=payload['CheckoutKey']
assert field(visitor.get(checkout+'?coupon=%20review20%20'),'CheckoutKey')==payload['CheckoutKey']
check('Coupon identity matters even for equal discounts, ignoring case and outer spaces')
status,order,location=visitor.request(checkout,payload)
assert status==200 and '/Order/Details/' in location and 'Total ₹45.00' in order and 'REVIEW20' in order
assert visitor.request(checkout,payload)[2]==location
check('Reconfirmed total persists once and repeated submission returns the same order')

visitor.post('/Customer/Cart/Add',dict(id=1,quantity=1),'/Customer/Home/Details/1')
quote=visitor.get(checkout+'?coupon=REVIEW20')
assert 'Total ₹45.00' in quote
legacy=dict(checkoutKey=str(uuid.uuid4()),coupon='REVIEW20',__RequestVerificationToken=field(quote,'__RequestVerificationToken'))
save('Offer',dict(offer,Id=offerId,Discount=20),'SaveAmounts')
place='/Customer/Cart/PlaceOrder'
status,review,location=visitor.request(place,legacy)
assert status==200 and 'cart changed' in review.lower() and 'Total ₹40.00' in review,location
check('Legacy GUID cannot bypass review of a changed offer')
quote=visitor.get(checkout+'?coupon=REVIEW20')
legacy.update(__RequestVerificationToken=field(quote,'__RequestVerificationToken'))
status,order,location=visitor.request(place,legacy)
assert status==200 and '/Order/Details/' in location and 'Total ₹40.00' in order
assert visitor.request(place,legacy)[2]==location
check('Reviewed GUID order accepts the revised price exactly once')

cart='/Customer/Cart'
peer=Client()
peer.login(details['Email'])
def put(item,count):
    assert visitor.post(cart+'/Add',dict(id=item,quantity=count),'/Customer/Home/Details/'+str(item))[0]==200

put(1,3)
put(2,1)
summary=visitor.get(checkout+'?coupon=REVIEW20')
assert 'Spice Kitchen' in summary and 'Revised · 3 × ₹50.00' in summary
assert 'Test dish 2 · 1 × ₹100000.00' in summary and 'Subtotal ₹100150.00' in summary
assert 'Discount ₹20030.00' in summary and 'Total ₹80120.00' in summary
check('Checkout shows restaurant, all items, quantities, unit prices, subtotal and discount')
ids=re.findall(r'action="/Customer/Cart/Update".*?name="id" value="(\d+)"',visitor.get(cart))
assert len(ids)==2
assert visitor.post(cart+'/Remove',dict(id=ids[1]),cart)[0]==200
line=ids[0]

def race(left,right):
    gate=Barrier(2,timeout=10)
    def send(client,path,data):
        token=field(client.get(cart),'__RequestVerificationToken')
        gate.wait()
        return client.request(cart+path,dict(data,__RequestVerificationToken=token))
    with ThreadPoolExecutor(2) as pool:
        futures=[pool.submit(send,client,*request) for client,request in [(visitor,left),(peer,right)]]
        return [task.result() for task in futures]

updates=race(('/Update',dict(id=line,quantity=5)),('/Update',dict(id=line,quantity=8)))
assert all(r[0]==200 for r in updates)
assert field(visitor.get(cart),'quantity') in ('5','8')
check('Concurrent device updates persist one complete submitted quantity')
update,remove=race(('/Update',dict(id=line,quantity=9)),('/Remove',dict(id=line)))
assert update[0] in (200,404) and remove[0]==200 and 'Your cart is empty' in peer.get(cart)
check('Concurrent update cannot restore a removed item')
put(1,2)
line=field(peer.get(cart),'id')
before=visitor.get('/Customer/Order').count('Track order')
order,remove=race(('/PlaceOrder',order_form(visitor)),('/Remove',dict(id=line)))
assert order[0]==200 and 'Your cart is empty' in visitor.get(cart)
placed='/Order/Details/' in order[2]
assert visitor.get('/Customer/Order').count('Track order')==before+int(placed)
if placed:
    assert remove[0]==404 and 'Total ₹100.00' in order[1]
else:
    assert remove[0]==200 and 'cart changed' in order[1].lower() and 'Place order</button>' not in order[1]
check('Concurrent removal and checkout have exactly one winner')

# Two tabs use the same cookies, but each submits its own original form token.
put(1,1)
tab1=visitor.get(legacyOrder)
oldToken=field(tab1,'__RequestVerificationToken')
visitor.post(cart+'/Update',dict(id=field(tab1,'id'),quantity=2),cart)
tab2=visitor.get(legacyOrder)
freshToken=field(tab2,'__RequestVerificationToken')
assert freshToken!=oldToken and field(tab2,'quantity')=='2'
guid=str(uuid.uuid4())
staleGuid=visitor.request(legacyOrder,dict(checkoutKey=guid,__RequestVerificationToken=oldToken))
staleBare=visitor.request(legacyOrder,dict(__RequestVerificationToken=oldToken))

for result,kind in [(staleGuid,'GUID'),(staleBare,'token-only')]:
    status,body,url=result
    assert status==200 and 'cart changed' in body.lower() and 'Total ₹100.00' in body,url
    check('Same-session second tab cannot replace the first '+kind+' review')
freshPost=dict(checkoutKey=guid,__RequestVerificationToken=freshToken)
status,body,url=visitor.request(legacyOrder,freshPost)
assert status==200 and '/Order/Details/' in url and 'Total ₹100.00' in body
assert visitor.request(legacyOrder,freshPost)[2]==url
check('Second tab retains its own review and a GUID retry returns the same order')

# The original menu form has no availability checkbox.
dish=dict(Id=1,RestaurantId=1,CategoryId=1,SubCategoryId=1,Name='Hidden dish',Price=50)
save('MenuItem',dict(dish,IsAvailable='false'))
product='/Customer/Home/Details/1'
assert visitor.request(product)[0]==404
legacyFields={'MenuItem.'+k:v for k,v in dict(dish,Name='Edited hidden dish',Price=55).items()}
status,body,_=owner.post('/Admin/MenuItem/Edit/1',legacyFields,'/Admin/MenuItem/Edit/1')
assert status==200 and 'Edited hidden dish' in body
assert visitor.request(product)[0]==404
check('Legacy menu edit keeps an unavailable item hidden')
save('MenuItem',dict(dish,Name='Edited hidden dish',IsAvailable='true'))
assert 'Edited hidden dish' in visitor.get(product)
check('Explicit availability still restores a hidden dish')

# Legacy validation stays on the dish, without mutating the cart.
oldAdd='/Customer/CartItem/AddToCart/1'
for count in (0,-1,2147483648,'invalid'):
    status,body,url=visitor.post(oldAdd,dict(MenuItemId=1,Count=count),product)
    assert status==200 and url==BASE+oldAdd and 'Edited hidden dish' in body
    assert 'id="Count"' in body and 'role="alert"' in body and 'Quantity' in body
    assert field(body,'quantity')=='1'
check('Invalid or unrepresentable quantities default to one')
assert 'Your cart is empty' in visitor.get(cart)
check('Legacy invalid quantities redisplay the dish without adding it')
assert visitor.post('/Customer/CartItem/AddToCart',dict(MenuItemId=999999,Count=1),product)[0]==404
assert visitor.request(oldAdd,dict(MenuItemId=1,Count=1))[0]==400
check('Missing legacy dish returns 404 and antiforgery is required')
put(1,1)
status,body,url=visitor.post(oldAdd,dict(MenuItemId=1,Count=2147483647),product)
assert url==BASE+oldAdd and 'Maximum quantity' in body and field(visitor.get(cart),'quantity')=='1'
check('Legacy cumulative overflow preserves the cart and shows the quantity error')
assert field(body,'quantity')=='2147483647'
check('A valid quantity survives cumulative overflow for correction')

# An item can sell out after review. Neither the UI nor a direct POST may order it.
prior=order_form(visitor)
save('MenuItem',dict(dish,Name='Edited hidden dish',IsAvailable='false'))
blocked=visitor.get(cart)
assert 'Edited hidden dish' in blocked and 'Currently unavailable' in blocked
assert 'action="/Customer/Cart/Remove"' in blocked and 'Continue to checkout' not in blocked
assert re.search(r'<button[^>]*disabled[^>]*>PlaceOrder',blocked)
review=visitor.get(checkout)
assert 'Currently unavailable' in review and re.search(r'<button[^>]*disabled[^>]*>Place order',review)
assert 'href="/Customer/Cart"' in review
check('Unavailable item identified and both order buttons disabled')
status,body,url=visitor.request(legacyOrder,prior)
assert status==200 and '/Order/Details/' not in url and 'Currently unavailable' in body
assert visitor.post(oldAdd,dict(MenuItemId=1,Count=1),cart)[0]==404
assert 'Your cart is empty' in visitor.post(cart+'/Remove',dict(id=field(blocked,'id')),cart)[1]
check('Server blocks a sold-out dish after review and allows its removal')

# Name and description each invalidate a quote even when the price is unchanged.
dish.update(IsAvailable='true',Description='Original ingredients')
save('MenuItem',dish)
put(1,1)
prior=order_form(visitor)
for prop,value in [('Name','Renamed dish'),('Description','Contains peanuts')]:
    dish[prop]=value
    save('MenuItem',dish)
    status,review,url=visitor.request(legacyOrder,prior)
    assert status==200 and 'cart changed' in review.lower() and value in review and 'Total ₹50.00' in review
    updated=field(review,'CheckoutKey')
    assert updated!=prior['checkoutKey']
    prior=dict(checkoutKey=updated,__RequestVerificationToken=field(review,'__RequestVerificationToken'))
    check('Same-price '+prop+' change requires fresh confirmation')
status,body,url=visitor.request(legacyOrder,prior)
assert status==200 and '/Order/Details/' in url and 'Renamed dish' in body and 'Contains peanuts' in body
assert visitor.request(legacyOrder,prior)[2]==url
check('Reconfirmed dish details persist exactly once')

# Replay the actual admin form, including a stale copy from another tab.
def user_row():
    return next(r for r in re.findall(r'<tr>.*?</tr>',admin.get('/Admin/User'),re.S) if email in r)

def lock_form(row):
    assert 'action="/Admin/User/SetLock"' in row
    return {key:field(row,key) for key in ('id','locked','__RequestVerificationToken')}

setlock='/Admin/User/SetLock'
adminRow=next(r for r in re.findall(r'<tr>.*?</tr>',admin.get('/Admin/User'),re.S) if 'admin@fastbite.local' in r)
selfLock=lock_form(adminRow)
for desired in ('true','false'):
    status,message,_=admin.request(setlock,dict(selfLock,locked=desired))
    assert status==400 and 'You cannot lock your own account.' in message
assert admin.request(setlock,dict(selfLock,id=str(uuid.uuid4())))[0]==404
assert 'admin@fastbite.local' in admin.get('/Admin/User')
check('SetLock rejects self changes with 400 and unknown accounts with 404')
lock=lock_form(user_row())
assert lock['locked'].lower()=='true'
for _ in range(2):
    assert admin.request(setlock,lock)[0]==200 and 'Locked' in user_row()
unlock=lock_form(user_row())
assert unlock['locked'].lower()=='false'
for _ in range(2):
    assert admin.request(setlock,unlock)[0]==200 and 'Active' in user_row()
check('Repeated admin form submissions preserve the requested lock or unlock')
for invalid in ({'id':uid},{'id':uid,'locked':'invalid'}):
    assert admin.post(setlock,invalid,'/Admin/User')[0]==400
assert customer.post(setlock,dict(id=uid,locked='true'),cart)[0]==403
assert admin.request(setlock,dict(id=uid,locked='true'))[0]==400
check('Explicit lock state, admin role and antiforgery required')
probe=Client()
for _ in range(5):
    probe.post('/Identity/Account/Login',dict(Email=email,Password='wrong'))
assert 'Temporarily locked' in user_row()
assert admin.request(setlock,lock)[0]==200
assert 'Temporarily locked' not in user_row() and 'Locked' in user_row()
assert 'Account locked' in probe.post('/Identity/Account/Login',dict(Email=email,Password='FastBite@123'))[1]
assert admin.request(setlock,unlock)[0]==200
probe.login(email)
check('Admin lock supersedes a temporary sign-in lock and can be lifted')

for section,actor,prefix,fields in [
    ('Category',admin,'',dict(Name='Identity guard')),
    ('SubCategory',admin,'subCategory.',dict(Name='Identity guard',CategoryId=1)),
    ('Restaurant',owner,'',dict(RestaurantName='Identity guard',Address='Main road')),
    ('MenuItem',owner,'MenuItem.',dict(Name='Identity guard',RestaurantId=1,Price=45,CategoryId=1,SubCategoryId=1)),
    ('Offer',admin,'',dict(Name='GUARD20',CouponType='0',Discount=20,MinimumAmount=0,isActive='true'))]:
    root='/Admin/'+section
    form=root+'/Create'+('?restid=1' if section=='MenuItem' else '')
    data={prefix+k:v for k,v in fields.items()}
    data['__RequestVerificationToken']=field(actor.get(form),'__RequestVerificationToken')
    for path,itemId in [('Create',1),('Edit',None),('Edit',0),('Edit/1',0),('Edit/1',2),('Edit/1',None),('Edit/abc',1)]:
        posted=data.copy()
        if itemId is not None:posted[prefix+'Id']=itemId
        assert actor.request(root+'/'+path,posted)[0]==400,(section,path,itemId)
    status,body,_=actor.request(root+'/Create',data)
    label=fields.get('Name',fields.get('RestaurantName'))
    assert status==200 and sum(label in row for row in re.findall(r'<tr>.*?</tr>',body,re.S))==1,(section,status)
    ident=rowid(body,label)
    data[prefix+'Id']=ident
    data[prefix+('RestaurantName' if section=='Restaurant' else 'Name')]=label+'X'
    status,body,_=actor.request(root+'/Edit/'+str(ident),data)
    assert status==200 and rowid(body,label+'X')==ident
    check(section+' legacy create/edit IDs validated and matching edit preserved')

# Retire only the consenting owner's restaurants, keeping orders and other owners intact.
restaurant='/Admin/Restaurant'
personal='/Identity/Account/PersonalData'
deleteAccount='/Identity/Account/DeletePersonalData'
closing=dict(password='FastBite@123',confirmation='DELETE',closeRestaurants='true')
assert 'name="closeRestaurants"' in secondowner.get(personal)
def new_restaurant(label):
    status,body,_=secondowner.post(restaurant+'/Save',dict(Name=label,Address='Corner road'),restaurant+'/Create')
    assert status==200
    return rowid(body,label)
rid=new_restaurant('Retiring Cafe')
otherRid=new_restaurant('Second Cafe')
menuUrl='/Customer/Home/Menu/'+str(rid)
item=dict(Name='Retiring dish',RestaurantId=rid,Price=45,CategoryId=1,SubCategoryId=1,IsAvailable='true')
_,body,_=secondowner.post('/Admin/MenuItem/Save',item,'/Admin/MenuItem/Create?restid='+str(rid))
dishId=rowid(body,item['Name'])
put(dishId,1)
status,body,url=visitor.request(legacyOrder,order_form(visitor))
assert status==200 and '/Order/Details/' in url and 'Retiring dish' in body
history=urllib.parse.urlsplit(url).path
assert 'Resolve restaurant ownership' in secondowner.post(deleteAccount,closing,personal)[1]
assert 'Retiring dish' in visitor.get(menuUrl)
check('Active restaurant orders block owner deletion even with closure consent')
_,body,_=secondowner.post(change,dict(id=history.split('/')[-1],restid=rid,operation='cancel'),'/Customer/Order/Manage')
assert 'Cancel' in visitor.get(history)
assert 'Resolve restaurant ownership' in secondowner.post(deleteAccount,dict(password='FastBite@123',confirmation='DELETE'),personal)[1]
assert 'Password check failed' in secondowner.post(deleteAccount,dict(closing,password='wrong'),personal)[1]
assert 'Retiring dish' in visitor.get(menuUrl)
check('Closure requires separate consent and valid reauthentication')
put(dishId,1)
quote=order_form(visitor)
status,body,_=secondowner.post(deleteAccount,closing,personal)
assert status==200 and 'title="Manage"' not in body
assert 'Invalid email or password' in secondowner.post('/Identity/Account/Login',dict(Email=owneremail,Password='FastBite@123'))[1]
listing=visitor.get('/')
assert 'Retiring Cafe' not in listing and 'Second Cafe' not in listing and 'Spice Kitchen' in listing
assert visitor.request(menuUrl)[0]==404 and visitor.request('/Customer/Home/Menu/'+str(otherRid))[0]==404
assert visitor.request('/Customer/Home/Details/'+str(dishId))[0]==404
assert 'Retiring Cafe' in visitor.get(history) and 'Retiring dish' in visitor.get(history)
check('Owner deletion hides both restaurants and preserves historical customer orders')
assert 'Currently unavailable' in visitor.request(legacyOrder,quote)[1]
assert 'Currently unavailable' in visitor.get(cart)
check('An old cart cannot order from a closed restaurant')

# The disposable app runs without an Azure identity or Cosmos endpoint.
zones = Client()
home = zones.get('/')
assert 'Explore restaurants' in home and 'href="/delivery"' not in home
check('Home keeps the restaurant catalogue separate from PIN lookup')
assert 'Check delivery' in zones.get('/delivery')
check('Delivery form accessible anonymously')
for pin in ('', '012345', '11000', '1100012', '11000x'):
 assert 'six-digit Indian PIN' in zones.get('/delivery?pin=' + pin)
check('Invalid PIN rejected before Cosmos lookup')
status, body, _ = zones.request('/delivery?pin=110001')
assert status == 503 and 'temporarily unavailable' in body
check('Missing Cosmos configuration does not claim coverage')
