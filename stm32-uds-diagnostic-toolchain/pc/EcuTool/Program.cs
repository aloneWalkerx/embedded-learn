// 相当于 Java 的 package，全项目统一叫这个名
namespace EcuTool
{
    // internal=只有本程序集可见；static=不用 new
    internal static class Program
    {
        /// <summary>
        ///  The main entry point for the application.
        /// </summary>
         // [STAThread] 必须写在入口上：声明主线程是"单线程套间"。
        // 串口、剪贴板、OpenFileDialog 都要求它；少了偶发 InvalidOperationException，而且极难查。
        [STAThread]
        // 程序真正的第一行，等价于 Java 的 main
        static void Main()
        {
            // To customize application configuration such as set high DPI settings or default font,
            // see https://aka.ms/applicationconfiguration.
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
        }
    }
}