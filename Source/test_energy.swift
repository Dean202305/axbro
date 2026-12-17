import Foundation
@main struct EnergyTests {
    static func main() {
        let limits = Limits(points:200,yuan:10,dollars:2)
        for (value,e) in [("2,100",100.0),("200",10),("100",5),("99",4.95),("0",0)] {
            precondition(limits.energy(id:"workbuddy",value:value) == e)
        }
        precondition(limits.energy(id:"deepseek",value:"¥5") == 5)
        precondition(limits.energy(id:"deepseek",value:"$2") == 10)
        precondition(limits.energy(id:"deepseek",value:"—") == nil)
        precondition(limits.energy(id:"agy",value:"75%") == 75)
        precondition(!Limits(points:0).valid)
        var alarm = BalanceAlarm()
        precondition(alarm.observe("workbuddy",energy:10))
        precondition(!alarm.observe("workbuddy",energy:nil))
        precondition(!alarm.observe("workbuddy",energy:1))
        precondition(!alarm.observe("workbuddy",energy:11))
        precondition(alarm.observe("workbuddy",energy:0))
        precondition(DesktopQuota.task(["发送","停止生成"],id:"deepseek") == true)
        precondition(DesktopQuota.task(["发送"],id:"workbuddy") == false)
        precondition(DesktopQuota.task([],id:"claude") == nil)
        print("Energy and task tests passed")
    }
}
