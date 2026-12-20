import Foundation
@main struct DesktopQuotaTests {
    static func main() {
        for (input, expected) in [("积分余额 1,203.45 刷新 购买积分","1,203.45"),("积分余额 0 刷新","0"),("积分余额 45.00 刷新","45.00")] {
            precondition(DesktopQuota.points(input) == expected)
        }
        for input in ["签到 100 积分","积分余额 100% 刷新","邀请 650 积分/人","积分余额 1,23 刷新","积分余额 -- 刷新","消费 12 刷新","积分余额 12 购买"] {
            precondition(DesktopQuota.points(input) == nil)
        }
        precondition(DesktopQuota.claudeUsage(["Current session","Resets later","15% used","All models","20% remaining"]) == [["5 小时","85%"],["每周","20%"]])
        precondition(DesktopQuota.claudeUsage(["当前会话","已使用 37%","所有模型","剩余 8%"]) == [["5 小时","63%"],["每周","8%"]])
        precondition(DesktopQuota.claudeUsage(["Free plan","20% used","All models","125% used","20%"]).isEmpty)
        print("10 desktop points and 3 Claude tests passed")
    }
}
