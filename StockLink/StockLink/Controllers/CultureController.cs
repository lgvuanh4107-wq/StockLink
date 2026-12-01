using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace StockLink.Controllers
{
    [AllowAnonymous]
    public class CultureController : Controller
    {
        // /Culture/Set?culture=en&returnUrl=/Products
        [HttpGet]
        public IActionResult Set(string culture, string? returnUrl = null)
        {
            if (culture != "vi" && culture != "en") culture = "vi";

            // Culture (định dạng số) giữ en-US để ô nhập giá không bị lỗi dấu phẩy,
            // UICulture là ngôn ngữ hiển thị (vi hoặc en)
            Response.Cookies.Append(
                CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture("en-US", culture)),
                new CookieOptions
                {
                    Expires = DateTimeOffset.UtcNow.AddYears(1),
                    IsEssential = true,
                    SameSite = SameSiteMode.Lax
                });

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return LocalRedirect(returnUrl);
            return RedirectToAction("Index", "Home");
        }
    }
}