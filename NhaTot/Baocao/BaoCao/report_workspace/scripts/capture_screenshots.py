import os
import time
from selenium import webdriver
from selenium.webdriver.edge.options import Options
from selenium.webdriver.common.by import By

BASE = "http://localhost:5124"
OUT_DIR = r"d:\File\QLHS\BaoCao\report_workspace\images\screenshots"
os.makedirs(OUT_DIR, exist_ok=True)


def make_driver():
    opts = Options()
    opts.add_argument("--headless=new")
    opts.add_argument("--window-size=1440,900")
    opts.add_argument("--disable-gpu")
    opts.add_argument("--no-sandbox")
    driver = webdriver.Edge(options=opts)
    driver.set_page_load_timeout(20)
    return driver


def login(driver, username, password):
    driver.get(f"{BASE}/Account/Logout")
    time.sleep(0.5)
    driver.get(f"{BASE}/Account/Login")
    time.sleep(0.6)
    driver.find_element(By.NAME, "TenDangNhap").clear()
    driver.find_element(By.NAME, "TenDangNhap").send_keys(username)
    driver.find_element(By.NAME, "MatKhau").clear()
    driver.find_element(By.NAME, "MatKhau").send_keys(password)
    driver.find_element(By.CSS_SELECTOR, "button[type='submit']").click()
    time.sleep(1.2)


def snap(driver, path, filename):
    driver.get(f"{BASE}{path}")
    time.sleep(1.0)
    out = os.path.join(OUT_DIR, filename)
    driver.save_screenshot(out)
    print(f"Captured {out} (URL={driver.current_url})")


def main():
    driver = make_driver()
    try:
        # 1. Anonymous views
        snap(driver, "/Account/Login", "scr_s1_login.png")
        snap(driver, "/Home/Index", "scr_home_portal.png")

        # 2. Admin views
        login(driver, "admin", "123456")
        snap(driver, "/Admin/Home/Index", "scr_admin_dashboard.png")
        snap(driver, "/Admin/TaiKhoan", "scr_s1_taikhoan.png")
        snap(driver, "/Admin/NamHoc", "scr_s1_namhoc.png")
        snap(driver, "/Admin/KhoiLop", "scr_s1_khoilop.png")
        snap(driver, "/Admin/MonHoc", "scr_s1_monhoc.png")
        snap(driver, "/Admin/LopHoc", "scr_s2_lophoc.png")
        snap(driver, "/Admin/HocSinh", "scr_s2_hocsinh.png")
        snap(driver, "/Admin/GiaoVien", "scr_s2_giaovien.png")
        snap(driver, "/Admin/PhanCong", "scr_s3_phancong.png")
        snap(driver, "/Admin/ThoiKhoaBieu", "scr_s3_tkb_admin.png")
        snap(driver, "/Admin/ChuyenCan", "scr_s4_chuyencan_admin.png")

        # 3. GiaoVien views
        gv_user = os.environ.get("QLHS_GV_USER", "gv_nguyenvana")
        login(driver, gv_user, "123456")
        snap(driver, "/GiaoVien/ThoiKhoaBieu", "scr_s3_tkb_gv.png")
        snap(driver, "/GiaoVien/DiemDanh", "scr_s4_diemdanh_gv.png")

        # 4. PhuHuynh views
        ph_user = os.environ.get("QLHS_PH_USER", "ph_phamb")
        login(driver, ph_user, "123456")
        snap(driver, "/PhuHuynh/ThoiKhoaBieu", "scr_s3_tkb_ph.png")
        snap(driver, "/PhuHuynh/DiemDanh", "scr_s4_diemdanh_ph.png")
    finally:
        driver.quit()


if __name__ == "__main__":
    main()
