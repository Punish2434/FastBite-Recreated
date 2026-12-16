# कार्यान्वयन और जाँच की पद्धति

## Current Status

स्थानीय FastBite में पहचान, चार भूमिकाएँ, रेस्तराँ और मेन्यू प्रबंधन, कार्ट, कूपन, ऑर्डर व डिलीवरी जुड़े हैं। मूल प्रोजेक्ट की अलग प्रति से व्यवहार का मिलान किया गया है।

## Gap Analysis — प्राथमिकता

| प्राथमिकता | समस्या | स्थानीय स्थिति |
|---|---|---|
| P0 | पंजीकरण के बाद authenticated session नहीं बनना | CreateAsync → AddToRoleAsync → SignInAsync लागू और जाँचा |
| P0 | भूमिका/ownership के बिना प्रशासनिक बदलाव | Authorize और user-id आधारित query filters लागू |
| P0 | कीमत या कूपन ग्राहक से स्वीकार करना | server पर गणना; राशि integer paise में |
| P0 | एक checkout से अनेक orders | unique CheckoutKey और transaction लागू |
| P1 | खाली controller/actions और पृष्ठ | प्रमुख व्यवसाय प्रक्रियाएँ लागू |
| P1 | order state का मनमाना बदलाव | allowed transitions और Version concurrency token लागू |
| P1 | user lock के बाद पुराना session चालू रहना | हर authenticated request पर lock जाँच |
| P2 | डेटा restart में मिटना | SQLite persistence लागू |
| P2 | deployment lifecycle | backup/restore automation और monitoring शेष |
| P2 | बाहरी सेवाएँ | स्थानीय ईमेल परीक्षण उपलब्ध हैं। वास्तविक भुगतान, SMS और नक्शे शेष हैं |
| P2 | व्यापक परीक्षण | HTTP, ब्राउज़र, अपलोड, मोबाइल चौड़ाई और सीमित समवर्ती अनुरोध जाँचे गए |

## चरण 1 — पहचान और पंजीकरण

- **Current Status:** लॉगिन, पंजीकरण, logout, प्रोफ़ाइल संपादन, पासवर्ड परिवर्तन, ईमेल पुष्टि, पासवर्ड रीसेट और roles उपलब्ध।
- **Gap Analysis:** स्रोत के दिखाई दिए Register POST में उपयोगकर्ता बनाने का काम अधूरा था। `Manage` link दिखना sign-in पर निर्भर था; केवल link जोड़ना समाधान नहीं होता।
- **Required Changes:** user बनाएँ, परिणाम जाँचें, भूमिका जोड़ें, फिर sign in करें। विफलता पर validation दिखाएँ। Production में स्वयं admin चुनने की सुविधा बंद रखें।
- **File/Folder Location:** `FastBite/Areas/Identity/Controllers/AccountController.cs`, `Models/ViewModels.cs`, `Program.cs`, `Areas/Identity/Views/Account/`।
- **Updated Code:** पूरी executable implementation इन फ़ाइलों में है। `RegisterInput` input validation करता है; controller Identity के परिणाम संभालता है; layout authenticated उपयोगकर्ता को `title="Manage"` link देता है।
- **Expected Output:** सफल पंजीकरण के बाद `Hello email!` दिखे और protected cart खुल सके।
- **Verification Steps:** `tests/p1.py` से ईमेल, पासवर्ड, प्रोफ़ाइल, रेस्तराँ की श्रेणियाँ और माइग्रेशन जाँचें। `smoke.py` वास्तविक form token/cookie से register और चार demo logins जाँचता है।
- **सरल अर्थ:** खाता बना देना और उपयोगकर्ता को प्रवेश दे देना अलग काम हैं; दोनों पूरे होने पर आगे का खरीदारी प्रवाह चलता है।

## चरण 2 — डेटा और प्रबंधन

- **Current Status:** categories/subcategories, owner restaurants/menu, offers और user lock/unlock उपलब्ध। व्यवस्थापक अन्य खाते बना सकता है।
- **Gap Analysis:** केवल controller class या DbSet मौजूद होना feature पूरा होने का प्रमाण नहीं। form, validation, permission, save और response सभी चाहिए।
- **Required Changes:** owner-id के साथ records खोजें; category/subcategory संबंध जाँचें; उपयोग में मौजूद records हटाने पर समझने योग्य त्रुटि दें।
- **File/Folder Location:** `Data/ApplicationDbContext.cs`, `Models/Domain.cs`, `Areas/Admin/Controllers/`, `Views/Shared/Editor.cshtml`, `Views/Shared/Table.cshtml`।
- **Updated Code:** shared Editor/Table दोहराव घटाते हैं। `AdminBase` database conflicts संभालता है। प्रत्येक feature controller केवल अपने व्यवसाय नियम रखता है।
- **Expected Output:** मालिक केवल अपने रेस्तराँ बदले; ग्राहक admin URL खोलकर बदलाव न कर सके; invalid subcategory/menu combination न सहेजे।
- **Verification Steps:** category CRUD, referenced deletion, role rejection, दो मालिकों के बीच isolation, account lock/unlock जाँचें उपलब्ध।
- **सरल अर्थ:** navigation में विकल्प छिपाना पर्याप्त नहीं; server को भी पता होना चाहिए कि किसे क्या बदलने का अधिकार है।

## चरण 3 — कार्ट और कूपन

- **Current Status:** quantity update/remove, एक रेस्तराँ वाला cart, coupon और कुल राशि उपलब्ध।
- **Gap Analysis:** बदलने योग्य browser data पर भरोसा करने से गलत कीमत और discount स्वीकार हो सकता है।
- **Required Changes:** डेटाबेस से उपलब्ध वस्तुएँ और कीमत पढ़ें; मात्रा 1 से 2,147,483,647 तक रखें। fixed/percentage discount को कुल राशि तक सीमित करें।
- **File/Folder Location:** `Services/ShopService.cs`, `Areas/Customer/Controllers/CartController.cs`, `Areas/Customer/Views/Cart/`।
- **Updated Code:** `Add`, `Discount`, `CalculateDiscount`, `GetCart` व्यवसाय नियमों को एक स्थान पर रखते हैं। फ़ॉर्म में निश्चित छूट और न्यूनतम बिल रुपये में भरें। सर्वर इन्हें पैसों में बदलता है। कूपन या अंतिम राशि बदलने पर ग्राहक को नई राशि की पुष्टि करनी होती है।
- **Expected Output:** दो ₹249 व्यंजनों का ₹498 subtotal और WELCOME10 के बाद ₹448.20 total। दूसरे रेस्तराँ की वस्तु जोड़ने पर पुराना cart बदलता है।
- **Verification Steps:** सही/गलत coupon और restaurant switching की HTTP जाँचें उपलब्ध।
- **सरल अर्थ:** बिल दुकान तय करती है, ग्राहक का browser नहीं। पैसे को पूर्णांक paise में रखने से decimal rounding का अनचाहा अंतर घटता है।

## चरण 4 — ऑर्डर से डिलीवरी

- **Current Status:** checkout, history, details, स्वीकार करना, तैयारी, cancel, delivery claim, pickup और completion उपलब्ध।
- **Gap Analysis:** दोहरे submit से duplicate order तथा पुराने page से status बदलना सामान्य समस्याएँ हैं।
- **Required Changes:** एक transaction में order और lines सहेजकर cart साफ करें; unique checkout key से दोहरा submit पहचानें; क्रमबद्ध states और version check लागू करें।
- **File/Folder Location:** `Services/ShopService.cs`, `Areas/Customer/Controllers/OrderController.cs`, `Models/Domain.cs`, `Areas/Customer/Views/Order/`।
- **Updated Code:** कीमतों/नामों की order snapshot रहती है। बाद में menu बदलने पर पुराने बिल नहीं बदलते। `OwnerTransition` केवल स्वीकृत अवस्था परिवर्तन देता है। `Version` concurrency token पुरानी स्थिति वाले save को रोकता है।
- **Expected Output:** Pending → Approved → Ready → Assigned → PickedUp → Delivered; मालिक Pending/Approved को Cancelled कर सकता है।
- **Verification Steps:** वास्तविक HTTP workflow से सभी अवस्थाएँ, double-submit, cart cleanup और दूसरे ग्राहक से order isolation जाँचे गए।
- **सरल अर्थ:** ऑर्डर एक रसीद है। मेन्यू बदलने पर पिछली रसीद नहीं बदलनी चाहिए और एक बार भुगतान/submit जैसा बटन दबने पर दो रसीदें नहीं बननी चाहिए। इस संस्करण में वास्तविक भुगतान नहीं होता।

## चरण 5 — प्रस्तुति, persistence और सीमाएँ

- **Current Status:** responsive लाल FastBite navigation, menu cards, shared forms, local image asset और SQLite उपलब्ध।
- **Gap Analysis:** screenshot से सभी मूल pages/styles या hidden tests वापस प्राप्त नहीं किए जा सकते।
- मूल पते और फ़ॉर्म नाम बनाए रखते हुए साझा सेवाओं का उपयोग करें। सार्वजनिक तैनाती से पहले बैकअप और बाहरी सेवाएँ जाँचें।
- **File/Folder Location:** `Views/Shared/_Layout.cshtml`, `wwwroot/css/site.css`, `Services/ImageService.cs`, `Data/SeedData.cs`, `README.md`।
- **Updated Code:** पूरा स्थानीय स्रोत इन्हीं फ़ाइलों में है। कोई payment success, email sent या GPS delivery का बनावटी दावा नहीं।
- **Expected Output:** localhost:5080 पर स्थायी demo data के साथ पूरा मुख्य प्रवाह।
- बिल्ड के बाद README में दिए HTTP, Playwright और Selenium परीक्षण चलाएँ।
- **सरल अर्थ:** पहले चलने वाला सही मूल प्रवाह बनाएँ; जिन बाहरी सेवाओं की जानकारी नहीं है उन्हें साफ तौर पर शेष रखें।

## किसी अपरिचित .NET परियोजना को समझने का सही क्रम

1. **बिना बदलाव baseline बनाएँ।** README, परियोजना लक्ष्य, startup command, config keys और tests पढ़ें। वर्तमान build/test परिणाम सुरक्षित करें।
2. **एक user journey चुनें।** उदाहरण: Register → Login → Restaurant → Cart → Checkout। पूरे repository को एक साथ पढ़ने से पहले इस एक रास्ते को समझें।
3. **अनुरोध का मार्ग बनाएँ।** URL → routing/Area → controller action → input model → service → DbContext → entity → view/redirect। `Program.cs`/पुराने `Startup.cs` से शुरू करें।
4. **पहली असली विफलता खोजें।** `NoSuchElementException` केवल बताता है कि अपेक्षित HTML नहीं मिला। पिछले POST का परिणाम, validation errors, redirect URL, session cookie और server log जाँचें।
5. **अनुमान का छोटा प्रमाण लें।** पंजीकरण fail हो तो पहले IdentityResult.Errors और ModelState देखें; तुरंत Selenium delay या layout बदलना उचित नहीं।
6. **प्रत्येक feature की पूर्णता जाँचें।** GET page, POST binding, server validation, authorization, save, error path, redirect और view सभी जुड़े होने चाहिए।
7. **छोटा परिवर्तन करें।** पहले register जैसे upstream blocker ठीक करें; फिर केवल संबंधित checks चलाएँ। downstream failures कई बार अपने आप हटते हैं।
8. **नकारात्मक रास्ते जाँचें।** गलत role, दूसरे user का id, duplicate नाम, invalid coupon, negative quantity और repeated request। सफल happy path पर्याप्त नहीं।
9. **सीमाएँ लिखें।** जो जाँचा है वही verified कहें। source न होने पर exact copy या hidden tests pass होने का दावा न करें।

इस क्रम से समय बचता है क्योंकि हर बदलाव एक देखी गई समस्या और जाँचे जा सकने वाले परिणाम से जुड़ा होता है।

## P2 लागू किए गए बदलाव

- `AccountController.TwoFactor.cs` मौजूदा Identity सेवाओं से प्रमाणक की कुंजी, दूसरे चरण और रिकवरी कोड संभालता है। दूसरे चरण के दौरान पासवर्ड बदलने पर पुरानी अधूरी लॉगिन प्रक्रिया अमान्य हो जाती है।
- `Services/ExternalLogin.cs` GitHub का OAuth विन्यास रखता है। `AccountController.External.cs` खाते को जोड़ने, हटाने और प्रवेश देने का काम करता है।
- `AccountController.Data.cs` डाउनलोड के लिए केवल ज़रूरी फ़ील्ड चुनता है। खाता हटने पर सभी संबंधित बदलाव एक ही डेटाबेस लेनदेन में होते हैं।
- `Data/SeedData.cs` खाली स्थापना में ही नमूने जोड़ता है। दोबारा शुरू करने पर हटाया गया नमूना खाता वापस नहीं आता।
- `tests/p2.py` और `tests/p2.cjs` स्थानीय OAuth, प्रमाणक, रिकवरी, निजी डेटा और डेटाबेस की जाँच करते हैं। उपयोग के निर्देश README में हैं।

## पुराने लिंक और ग्राहक मेन्यू की जाँच

- `HomeController.Menu` में श्रेणियाँ उनके आईडी के क्रम में आती हैं। किसी रेस्तराँ में अनुपलब्ध श्रेणियाँ छिपी रहती हैं।
- `AccountController.Profile.cs` पुराने Base64Url आवरण को हटाता है। ईमेल पुष्टि और परिवर्तन में Identity उसी खाते और उद्देश्य का टोकन जाँचती है। पासवर्ड रीसेट में केवल कोड मिलने पर `ResetPassword.cshtml` खाता पहचानने के लिए ईमेल भी माँगता है। सत्यापन के बाद ही पासवर्ड बदलता है।
- `tests/p1.py` और `tests/p1.cjs` अलग अस्थायी डेटाबेस और स्थानीय ईमेल सेवा पर नए टोकन को पुराने प्रारूप में बदलकर जाँचते हैं। मूल सर्वर की कुंजियाँ या उपयोगकर्ता डेटा आयात नहीं किए जाते।

## अंतिम तुलना के बाद P2

- `ShopService` और `CartController` मात्रा जोड़ने से पहले सीमा जाँचते हैं। कीमत की गणना बड़े संख्यात्मक प्रकार में होती है। कुल राशि संग्रह सीमा से अधिक हो तो ग्राहक कार्ट में मात्रा घटा सकता है।
- कूपन के दोनों सिरों के खाली स्थान हटते हैं और अक्षर बड़े होते हैं। बीच के खाली स्थान और विशेष चिह्न मान्य हैं। खाली कोड अस्वीकार होता है।
- `MenuItemController` खाली विवरण को रिक्त पाठ के रूप में सहेजता है। पुराने डेटाबेस में बदलाव आवश्यक नहीं है।
- `/Customer/Home/Privacy` पर संग्रहित जानकारी और खाते के विकल्प मिलते हैं।
- `AccountController.Manage.cs` पुराने फ़ॉर्म नामों को मौजूदा खाता क्रियाओं से जोड़ता है। निजी डेटा और सुरक्षा बदलावों पर पुनः पहचान की शर्तें बनी रहती हैं। पुराने रिकवरी कोड दोबारा नहीं दिखते।
- `ImageService` केवल इसी ऐप के बनाए नाम वाले अपलोड हटाता है। किसी दूसरे व्यंजन या रेस्तराँ में उपयोग हो रहा चित्र सुरक्षित रहता है। पहले से पड़ी अनाथ फ़ाइलों की सामूहिक सफ़ाई नहीं होती।
- मोबाइल चौड़ाई और एक साथ आए अनुरोधों की जाँच `tests/p2_final.py` और `tests/p2_final.cjs` में है। चलाने की विधि README में है।
