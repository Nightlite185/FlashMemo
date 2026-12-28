using System.Reflection;
using System.Windows.Threading;
using AutoMapper;
using FlashMemo.Model;
using FlashMemo.Model.Persistence;
using FlashMemo.Repositories;
using FlashMemo.Services;
using FlashMemo.ViewModel.Bases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace FlashMemo.Tests;

public static class Helpers
{
    public static SafetyNet GetSafetyNet(IDialogService? dialogs = null)
        => new(NullLogger<SafetyNet>.Instance, dialogs ?? Mock.Of<IDialogService>());

    public static ImportService CreateImportService(IDbContextFactory<AppDbContext> factory, IDialogService dialogs,
        INoteSerializer? serializer = null, ILastSessionService? lastSession = null)
    {
        serializer ??= new XamlNoteSerializer();
        var net = GetSafetyNet(dialogs);
        var hasher = new NoteHasher(serializer, net, factory, NullLogger<NoteHasher>.Instance);
        return new ImportService(factory, dialogs, net, serializer, hasher,
            lastSession ?? Mock.Of<ILastSessionService>(), NullLogger<ImportService>.Instance);
    }

    public static ExportService CreateExportService(INoteSerializer serializer, IList<CardEntity> cards,
        IDialogService? dialogs = null)
    {
        var query = new Mock<ICardQueryService>(MockBehavior.Strict);
        query.Setup(service => service.GetAllFromUser(It.IsAny<long>())).ReturnsAsync(cards);
        query.Setup(service => service.GetCardsWhere(It.IsAny<Filters>(), CardsOrder.Created, SortingDirection.Ascending))
            .ReturnsAsync(cards);

        dialogs ??= Mock.Of<IDialogService>();
        return new ExportService(serializer, query.Object, dialogs, GetSafetyNet(dialogs),
            Mock.Of<IUserRepo>(), Mock.Of<ILastSessionService>());
    }

    // FlowDocument conversion needs an STA thread, but no Application or window.
    public static Task RunOnSta(Action action)
        => RunOnSta(() => { action(); return Task.CompletedTask; });

    public static Task RunOnSta(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke((Action)(async () =>
            {
                try { await action(); completion.SetResult(); }
                catch (Exception exception) { completion.SetException(exception); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    public static IMapper GetMapper()
    {
        return new MapperConfiguration(cfg => 
        cfg.AddProfile<MappingProfile>(), new LoggerFactory())
        .CreateMapper();
    }

    public static TField GetPrivateField<TField>(this object from, string fieldName)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        
        FieldInfo field = from.GetType().GetField(fieldName, flags) 
            ?? throw new InvalidOperationException(
            "Couldnt find field with given name.");
            
        return (TField?)field.GetValue(from) 
            ?? throw new NullReferenceException("Couldnt get the field from object.");
    }

    public static async Task ReloadDomain(this BaseVM vm, IVMEventBus bus)
    {
        vm.OnFocusLost();
        bus.NotifyDomain();
        await vm.OnFocusGained();
    }
}